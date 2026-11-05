"""
Local web server + UI backend.

Binds to 127.0.0.1 only. The UI (served at /) shows the live stream and sends
input events back here, which are forwarded to WebDriverAgent on the phone.
"""
from __future__ import annotations

import datetime
import threading
import time
from pathlib import Path

import requests
from flask import Flask, jsonify, request, send_from_directory, Response

from .util import log

UI_DIR = Path(__file__).parent / "ui"


class FrameState:
    """Latest screen frame shared between source threads and HTTP handlers."""

    def __init__(self):
        self.lock = threading.Lock()
        self.data: bytes = b""
        self.ext: str = "jpeg"
        self.ts: float = 0.0
        self.w: int = 0
        self.h: int = 0
        self.source: str = ""            # "mjpeg" | "screenshot"
        self.fps: float = 0.0
        self._count = 0
        self._count_t = time.time()
        self.stop = False

    def put(self, data: bytes, ext: str):
        with self.lock:
            self.data = data
            self.ext = ext
            self.ts = time.time()
            try:
                self.w, self.h = _image_size(data, ext)
            except Exception:  # noqa: BLE001
                pass
            self._count += 1
            now = time.time()
            if now - self._count_t >= 2.0:
                self.fps = self._count / (now - self._count_t)
                self._count = 0
                self._count_t = now

    def get(self):
        with self.lock:
            return self.data, self.ext, self.ts


def _image_size(data: bytes, ext: str) -> tuple[int, int]:
    from PIL import Image
    import io
    with Image.open(io.BytesIO(data)) as im:
        return im.size


class Bridge:
    """Holds the WDA client, connection info, and frame source threads."""

    def __init__(self, wda, cm):
        self.wda = wda            # ibridge.wda.WdaClient
        self.cm = cm              # ibridge.tunnel.ConnectionManager
        self.frames = FrameState()
        self.points: tuple[int, int] | None = None
        self.last_error = ""
        self._threads: list[threading.Thread] = []

    # ------------------------------------------------------------- lifecycle
    def start(self):
        self._refresh_points()
        if self.cm.info.mjpeg_base:
            t = threading.Thread(target=self._mjpeg_source, daemon=True)
        else:
            t = threading.Thread(target=self._screenshot_source, daemon=True)
        t.start()
        self._threads.append(t)
        # watchdog: if mjpeg yields nothing for 5s, switch to screenshots
        w = threading.Thread(target=self._watchdog, daemon=True)
        w.start()
        self._threads.append(w)

    def _refresh_points(self):
        try:
            self.points = self.wda.window_size_points()
            log.info("screen (points): %sx%s", *self.points)
        except Exception as e:  # noqa: BLE001
            self.points = self.points or (390, 844)
            log.warning("could not read window size (%s), assuming %sx%s",
                        e, *self.points)

    def _watchdog(self):
        deadline = time.time() + 6
        while time.time() < deadline and not self.frames.stop:
            time.sleep(1)
        if self.frames.data and self.frames.source == "mjpeg":
            return
        if not self.frames.data:
            log.info("MJPEG stream not producing frames - switching to screenshot mode (~8 fps)")
            self.frames.source = ""
            t = threading.Thread(target=self._screenshot_source, daemon=True)
            t.start()
            self._threads.append(t)

    # ----------------------------------------------------------- frame sources
    def _mjpeg_source(self):
        url = self.cm.info.mjpeg_base.rstrip("/") + "/"
        log.info("stream source: MJPEG %s", url)
        self.frames.source = "mjpeg"
        buf = b""
        while not self.frames.stop:
            try:
                with requests.get(url, stream=True, timeout=(4, 15)) as r:
                    r.raise_for_status()
                    buf = b""
                    for chunk in r.iter_content(8192):
                        if self.frames.stop:
                            return
                        buf += chunk
                        while True:
                            soi = buf.find(b"\xff\xd8\xff")
                            if soi < 0:
                                buf = buf[-2:]
                                break
                            eoi = buf.find(b"\xff\xd9", soi + 3)
                            if eoi < 0:
                                if soi > 0:
                                    buf = buf[soi:]
                                break
                            frame = buf[soi:eoi + 2]
                            buf = buf[eoi + 2:]
                            self.frames.put(frame, "jpeg")
            except Exception:  # noqa: BLE001
                if self.frames.stop:
                    return
                time.sleep(1.5)

    def _screenshot_source(self):
        if self.frames.source in ("", "mjpeg"):
            self.frames.source = "screenshot"
        log.info("stream source: screenshot polling")
        while not self.frames.stop:
            try:
                png = self.wda.screenshot_png(timeout=6)
                self.frames.put(png, "png")
                time.sleep(0.12)
            except Exception:  # noqa: BLE001
                if self.frames.stop:
                    return
                self.last_error = "screenshot failed (WDA alive?)"
                time.sleep(1.5)

    # ----------------------------------------------------------------- helpers
    def _to_points(self, nx: float, ny: float) -> tuple[int, int]:
        if not self.points:
            self._refresh_points()
        pw, ph = self.points
        # keep orientation in sync with the latest frame
        fw, fh = self.frames.w, self.frames.h
        if fw and fh and (fw > fh) != (pw > ph):
            self._refresh_points()
            pw, ph = self.points
        return max(0, min(int(nx * pw), pw - 1)), max(0, min(int(ny * ph), ph - 1))

    def _safe(self, fn, *args, **kwargs):
        try:
            fn(*args, **kwargs)
            self.last_error = ""
            return jsonify(ok=True)
        except requests.exceptions.ConnectionError:
            self.last_error = "lost connection to WebDriverAgent on the phone"
            return jsonify(ok=False, error=self.last_error), 502
        except Exception as e:  # noqa: BLE001
            self.last_error = f"{type(e).__name__}: {e}"
            log.warning("action failed: %s", self.last_error)
            return jsonify(ok=False, error=self.last_error), 500


def create_app(bridge: Bridge) -> Flask:
    app = Flask("ibridge", static_folder=None)

    # ------------------------------------------------------------------ pages
    @app.get("/")
    def index():
        return send_from_directory(UI_DIR, "index.html")

    @app.get("/status.json")
    def status():
        frames = bridge.frames
        info = bridge.cm.info
        device = bridge.cm.device
        return jsonify(
            ok=True,
            mode=info.mode,
            note=info.note,
            device=(device.name or "iPhone") if device else "iPhone",
            version=(device.version if device else "") or "",
            source=frames.source,
            fps=round(frames.fps, 1),
            has_frame=bool(frames.data),
            points={"w": bridge.points[0], "h": bridge.points[1]} if bridge.points else None,
            error=bridge.last_error,
        )

    # ------------------------------------------------------------------ stream
    def _multipart(frames_iter):
        return Response(frames_iter, mimetype="multipart/x-mixed-replace; boundary=frame")

    @app.get("/stream")
    def stream():
        def gen():
            last = 0.0
            boundary = b"--frame\r\n"
            while True:
                data, ext, ts = bridge.frames.get()
                if ts and ts != last:
                    last = ts
                    mime = "image/png" if ext == "png" else "image/jpeg"
                    head = (f"Content-Type: {mime}\r\n"
                            f"Content-Length: {len(data)}\r\n\r\n").encode()
                    yield boundary + head + data + b"\r\n"
                else:
                    time.sleep(0.01)
        return _multipart(gen())

    @app.get("/frame.jpg")
    def frame():
        data, ext, _ts = bridge.frames.get()
        if not data:
            return ("", 404)
        mime = "image/png" if ext == "png" else "image/jpeg"
        return Response(data, mimetype=mime, headers={"Cache-Control": "no-store"})

    # ------------------------------------------------------------------- input
    @app.post("/tap")
    def tap():
        b = request.get_json(force=True, silent=True) or {}
        x, y = bridge._to_points(float(b.get("nx", 0)), float(b.get("ny", 0)))
        return bridge._safe(bridge.wda.tap, x, y)

    @app.post("/doubletap")
    def doubletap():
        b = request.get_json(force=True, silent=True) or {}
        x, y = bridge._to_points(float(b.get("nx", 0)), float(b.get("ny", 0)))
        return bridge._safe(bridge.wda.double_tap, x, y)

    @app.post("/longpress")
    def longpress():
        b = request.get_json(force=True, silent=True) or {}
        x, y = bridge._to_points(float(b.get("nx", 0)), float(b.get("ny", 0)))
        return bridge._safe(bridge.wda.long_press, x, y, float(b.get("duration", 0.8)))

    @app.post("/drag")
    def drag():
        b = request.get_json(force=True, silent=True) or {}
        x1, y1 = bridge._to_points(float(b.get("nx1", 0)), float(b.get("ny1", 0)))
        x2, y2 = bridge._to_points(float(b.get("nx2", 0)), float(b.get("ny2", 0)))
        return bridge._safe(bridge.wda.drag, x1, y1, x2, y2, float(b.get("duration", 0.25)))

    @app.post("/scroll")
    def scroll():
        b = request.get_json(force=True, silent=True) or {}
        x, y = bridge._to_points(float(b.get("nx", 0)), float(b.get("ny", 0)))
        return bridge._safe(bridge.wda.scroll, x, y, int(b.get("dy", 0)))

    @app.post("/key")
    def key():
        b = request.get_json(force=True, silent=True) or {}
        return bridge._safe(bridge.wda.type_text, str(b.get("text", "")))

    @app.post("/button")
    def button():
        b = request.get_json(force=True, silent=True) or {}
        name = str(b.get("name", "home"))
        if name == "home":
            return bridge._safe(lambda: bridge.wda.go_home() or bridge.wda.press_button("home"))
        return bridge._safe(bridge.wda.press_button, name)

    @app.post("/lock")
    def lock():
        return bridge._safe(bridge.wda.lock)

    # ---------------------------------------------------------------- settings
    @app.post("/settings")
    def settings():
        b = request.get_json(force=True, silent=True) or {}
        fps = int(b.get("fps", 30))
        quality = int(b.get("quality", 70))
        scale = b.get("scale")
        return bridge._safe(bridge.wda.set_stream_settings, fps, quality, scale)

    @app.get("/settings")
    def settings_get():
        return jsonify(ok=True, settings=bridge.wda.get_stream_settings())

    # --------------------------------------------------------------- clipboard
    @app.get("/clipboard")
    def clipboard_get():
        try:
            return jsonify(ok=True, text=bridge.wda.get_clipboard())
        except Exception as e:  # noqa: BLE001
            return jsonify(ok=False, error=str(e)), 502

    @app.post("/clipboard")
    def clipboard_set():
        b = request.get_json(force=True, silent=True) or {}
        return bridge._safe(bridge.wda.set_clipboard, str(b.get("text", "")))

    # ------------------------------------------------------------------- pinch
    @app.post("/pinch")
    def pinch():
        b = request.get_json(force=True, silent=True) or {}
        x = y = None
        if b.get("nx") is not None and b.get("ny") is not None:
            x, y = bridge._to_points(float(b["nx"]), float(b["ny"]))
        return bridge._safe(bridge.wda.pinch, float(b.get("scale", 1.5)),
                            float(b.get("velocity", -1.0)), x, y)

    # --------------------------------------------------------------- ui source
    @app.get("/source")
    def source():
        try:
            xml = bridge.wda.page_source()
            return app.response_class(xml, mimetype="application/xml")
        except Exception as e:  # noqa: BLE001
            return jsonify(ok=False, error=str(e)), 502

    @app.get("/snapshot")
    def snapshot():
        try:
            png = bridge.wda.screenshot_png(timeout=8)
        except Exception as e:  # noqa: BLE001
            return jsonify(ok=False, error=str(e)), 500
        out_dir = Path.cwd() / "snapshots"
        out_dir.mkdir(exist_ok=True)
        path = out_dir / f"ibridge_{datetime.datetime.now():%Y%m%d_%H%M%S}.png"
        path.write_bytes(png)
        return jsonify(ok=True, path=str(path))

    return app
