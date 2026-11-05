"""
Minimal WebDriverAgent (WDA) HTTP client.

Talks to the WebDriverAgent app running on the iPhone (default port 8100 on the
device, usually reached through a usbmux/tunnel forward to 127.0.0.1).

Endpoints used (all defensive - WDA versions vary slightly):
  GET  /status
  POST /session                                {"capabilities": {}}
  GET  /session/{sid}/window/size              -> points size (for coord mapping)
  POST /session/{sid}/appium/settings          MJPEG framerate / quality
  POST /session/{sid}/wda/tap/0                {"x","y"}
  POST /session/{sid}/wda/doubleTap/0          {"x","y"}
  POST /session/{sid}/wda/touchAndHold/0       {"x","y","duration"}
  POST /session/{sid}/wda/dragfromtoforduration/0  {"fromX","fromY","toX","toY","duration"}
  POST /session/{sid}/wda/keys                 {"value": ["text"]}
  POST /session/{sid}/wda/press                {"name": "home"|"volumeUp"|...}
  POST /session/{sid}/wda/homescreen
  GET  /session/{sid}/screenshot               -> base64 PNG
  GET  /session/{sid}/wda/activeAppInfo
  GET/POST /session/{sid}/wda/getClipboard|setClipboard   base64 payload
  POST /session/{sid}/wda/pinch                {"scale","velocity"} (fallback: /execute mobile: pinch)
  GET  /session/{sid}/source                   XML UI tree (Phase 3: get_ui_tree)
"""
from __future__ import annotations

import base64
import json

import requests

from .util import log


class WdaError(RuntimeError):
    pass


class WdaClient:
    def __init__(self, base_url: str, timeout: float = 10.0):
        self.base = base_url.rstrip("/")
        self.timeout = timeout
        self.http = requests.Session()
        self.sid: str | None = None
        self.device_info: dict = {}

    # ------------------------------------------------------------------ core
    def _url(self, path: str) -> str:
        return f"{self.base}{path}"

    def _handle(self, resp: requests.Response) -> dict:
        try:
            data = resp.json()
        except ValueError:
            raise WdaError(f"non-JSON response (HTTP {resp.status_code}): {resp.text[:200]}")
        if isinstance(data, dict) and "value" in data:
            value = data["value"]
            # WebDriver error shape: {"value": {"error": ..., "message": ...}}
            if isinstance(value, dict) and value.get("error"):
                raise WdaError(f"{value.get('error')}: {value.get('message', '')}")
            return value if value is not None else {}
        return data if data is not None else {}

    def _get(self, path: str, timeout: float | None = None):
        r = self.http.get(self._url(path), timeout=timeout or self.timeout)
        r.raise_for_status()
        return self._handle(r)

    def _post(self, path: str, payload: dict | None = None, timeout: float | None = None):
        r = self.http.post(
            self._url(path),
            data=json.dumps(payload or {}),
            headers={"Content-Type": "application/json"},
            timeout=timeout or self.timeout,
        )
        r.raise_for_status()
        return self._handle(r)

    # ---------------------------------------------------------------- status
    def reachable(self, timeout: float = 2.5) -> bool:
        try:
            self.status(timeout=timeout)
            return True
        except Exception:
            return False

    def status(self, timeout: float | None = None) -> dict:
        try:
            value = self._get("/status", timeout=timeout)
        except requests.HTTPError as e:
            # some builds answer without /status JSON - treat 200-ish as alive
            if e.response is not None and e.response.status_code in (404, 405):
                return {}
            raise
        self.device_info = value if isinstance(value, dict) else {}
        return self.device_info

    def device_summary(self) -> str:
        d = self.device_info
        os_ = d.get("os", {}) if isinstance(d, dict) else {}
        ios = d.get("ios", {}) if isinstance(d, dict) else {}
        name = ios.get("model") or os_.get("name", "iPhone")
        ver = os_.get("version") or ios.get("simulatorVersion", "")
        return f"{name} iOS {ver}".strip()

    # --------------------------------------------------------------- session
    def ensure_session(self) -> str:
        if self.sid:
            return self.sid
        payload = {"capabilities": {"alwaysMatch": {}, "firstMatch": [{}]}}
        value = self._post("/session", payload, timeout=15)
        sid = None
        if isinstance(value, dict):
            sid = value.get("sessionId") or (value.get("capabilities", {}) or {}).get("sessionId")
        if not sid and isinstance(value, str):
            sid = value
        if not sid:
            raise WdaError(f"could not create WDA session, got: {value!r}")
        self.sid = sid
        log.info("WDA session created: %s", sid)
        return sid

    # ---------------------------------------------------------------- screen
    def window_size_points(self) -> tuple[int, int]:
        """Device screen size in *points* (the unit WDA tap coordinates use)."""
        value = self._get(f"/session/{self.sid}/window/size")
        if isinstance(value, dict) and "width" in value and "height" in value:
            return int(value["width"]), int(value["height"])
        raise WdaError(f"unexpected /window/size response: {value!r}")

    def screenshot_png(self, timeout: float = 8.0) -> bytes:
        value = self._get(f"/session/{self.sid}/screenshot", timeout=timeout)
        b64 = value if isinstance(value, str) else value.get("screenshot", "")
        if not b64:
            raise WdaError("empty screenshot response")
        return base64.b64decode(b64)

    def set_stream_settings(self, fps: int = 30, quality: int = 70,
                            scale: int | None = None) -> bool:
        """Best-effort: raise MJPEG framerate/quality/scale for a smoother stream.

        scale = preview resolution as a percentage of the native screen
        (WDA downscales frames before encoding - lower = lighter stream).
        """
        settings = {"mjpegServerFramerate": int(fps),
                    "mjpegServerScreenshotQuality": int(quality)}
        if scale:
            settings["mjpegServerScale"] = max(10, min(100, int(scale)))
        try:
            self._post(f"/session/{self.sid}/appium/settings",
                       {"settings": settings}, timeout=5)
            return True
        except Exception as e:  # noqa: BLE001 - settings are optional
            log.warning("could not set MJPEG settings (continuing with defaults): %s", e)
            return False

    def get_stream_settings(self) -> dict:
        """Read the MJPEG-related settings WDA is currently using."""
        try:
            value = self._get(f"/session/{self.sid}/appium/settings", timeout=5)
            if isinstance(value, dict):
                keys = ("mjpegServerFramerate", "mjpegServerScreenshotQuality",
                        "mjpegServerScale")
                return {k: value[k] for k in keys if k in value}
        except Exception:  # noqa: BLE001
            pass
        return {}

    # -------------------------------------------------------------- clipboard
    def set_clipboard(self, text: str) -> bool:
        """Copy PC text to the iPhone clipboard (sent to WDA base64-encoded).

        iOS 15+ caveat: Apple may require the WebDriverAgent app to be the
        foreground app for the system clipboard to accept writes. If this
        fails, see README 'Clipboard' in the troubleshooting table.
        """
        content = base64.b64encode(text.encode("utf-8")).decode("ascii")
        last_err: Exception = WdaError("no clipboard endpoint attempted")
        for path in (f"/session/{self.sid}/wda/setClipboard",
                     f"/session/{self.sid}/wda/clipboard"):
            try:
                self._post(path, {"content": content}, timeout=6)
                return True
            except (requests.HTTPError, WdaError) as e:
                last_err = e
        raise last_err

    def get_clipboard(self) -> str:
        """Read the iPhone clipboard (WDA answers base64; decoded here)."""
        last_err: Exception = WdaError("no clipboard endpoint attempted")
        for path in (f"/session/{self.sid}/wda/getClipboard",
                     f"/session/{self.sid}/wda/clipboard"):
            try:
                value = self._get(path, timeout=6)
                raw = ""
                if isinstance(value, str):
                    raw = value
                elif isinstance(value, dict):
                    raw = value.get("content") or value.get("value") or ""
                if not raw:
                    return ""
                try:
                    return base64.b64decode(raw).decode("utf-8", "replace")
                except Exception:  # noqa: BLE001 - already plaintext?
                    return str(raw)
            except (requests.HTTPError, WdaError) as e:
                last_err = e
        raise last_err

    # ----------------------------------------------------------------- pinch
    def pinch(self, scale: float = 1.5, velocity: float = -1.0,
              x: int | None = None, y: int | None = None) -> bool:
        """Pinch-to-zoom. scale > 1 zooms in, < 1 zooms out.

        Different WDA builds expose this differently - try the dedicated
        route first, then the Appium 'mobile: pinch' execute command.
        """
        center: dict = {"x": int(x), "y": int(y)} if x is not None and y is not None else {}
        attempts = [
            (f"/session/{self.sid}/wda/pinch",
             {"scale": float(scale), "velocity": float(velocity), **center}),
            (f"/session/{self.sid}/execute",
             {"script": "mobile: pinch",
              "args": {"scale": float(scale), "velocity": float(velocity), **center}}),
        ]
        last_err: Exception = WdaError("no pinch endpoint attempted")
        for path, payload in attempts:
            try:
                self._post(path, payload, timeout=8)
                return True
            except (requests.HTTPError, WdaError) as e:
                last_err = e
        raise last_err

    # ------------------------------------------------------------ ui tree
    def page_source(self, timeout: float = 20.0) -> str:
        """XML dump of the visible UI tree (accessibility labels + frames).

        This is the backbone of the future AI agent's get_ui_tree tool:
        it lets the LLM tap elements by label instead of blind coordinates.
        """
        value = self._get(f"/session/{self.sid}/source", timeout=timeout)
        if isinstance(value, str) and value.strip():
            return value
        if isinstance(value, dict):
            return str(value.get("value") or value)
        return str(value)

    # ----------------------------------------------------------------- input
    def tap(self, x: int, y: int):
        self._post(f"/session/{self.sid}/wda/tap/0", {"x": int(x), "y": int(y)}, timeout=5)

    def double_tap(self, x: int, y: int):
        payload = {"x": int(x), "y": int(y)}
        try:
            self._post(f"/session/{self.sid}/wda/doubleTap/0", payload, timeout=5)
        except requests.HTTPError:
            self._post(f"/session/{self.sid}/wda/doubleTap", payload, timeout=5)

    def long_press(self, x: int, y: int, duration: float = 0.8):
        self._post(
            f"/session/{self.sid}/wda/touchAndHold/0",
            {"x": int(x), "y": int(y), "duration": float(duration)},
            timeout=10,
        )

    def drag(self, x1: int, y1: int, x2: int, y2: int, duration: float = 0.25):
        self._post(
            f"/session/{self.sid}/wda/dragfromtoforduration/0",
            {"fromX": int(x1), "fromY": int(y1), "toX": int(x2), "toY": int(y2),
             "duration": float(duration)},
            timeout=10,
        )

    def scroll(self, x: int, y: int, delta: int):
        """Mouse-wheel style scroll: positive delta scrolls content up (see below)."""
        step = 110
        pixels = max(1, abs(delta)) * 2          # ~2x feels natural
        direction_up = delta > 0                  # wheel down -> swipe up
        x1, y1 = int(x), int(y + pixels / 2)
        x2, y2 = int(x), int(y - pixels / 2)
        if not direction_up:
            x1, y1, x2, y2 = x2, y2, x1, y1
        self.drag(x1, y1, x2, y2, duration=0.18)

    def type_text(self, text: str):
        """Type into the currently focused element (tap a text field first)."""
        if not text:
            return
        self._post(f"/session/{self.sid}/wda/keys", {"value": [text]}, timeout=8)

    # --------------------------------------------------------------- buttons
    def press_button(self, name: str) -> bool:
        """home / volumeUp / volumeDown ... Best-effort across WDA versions."""
        payload = {"name": name}
        for path in (f"/session/{self.sid}/wda/press",
                     f"/session/{self.sid}/wda/pressButton"):
            try:
                self._post(path, payload, timeout=5)
                return True
            except requests.HTTPError as e:
                code = e.response.status_code if e.response is not None else 0
                if code == 404:
                    continue
                raise
            except WdaError:
                continue
        return False

    def go_home(self) -> bool:
        try:
            self._post(f"/session/{self.sid}/wda/homescreen", {}, timeout=5)
            return True
        except Exception:  # noqa: BLE001
            return self.press_button("home")

    def lock(self) -> bool:
        for path in (f"/session/{self.sid}/wda/lock", f"/session/{self.sid}/wda/lockScreen"):
            try:
                self._post(path, {}, timeout=5)
                return True
            except Exception:  # noqa: BLE001
                continue
        return False

    # ----------------------------------------------------------------- misc
    def active_app(self) -> dict:
        try:
            return self._get(f"/session/{self.sid}/wda/activeAppInfo") or {}
        except Exception:  # noqa: BLE001
            return {}
