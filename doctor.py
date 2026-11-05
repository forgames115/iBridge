#!/usr/bin/env python3
"""
iBridge doctor - step-by-step self-test for the PC <-> iPhone setup.

Runs 8 checks in order, prints PASS / FAIL / WARN for each with a concrete
fix hint, and writes everything to doctor_report.txt next to this file.
It never changes anything on the phone - it is strictly read-only
(a WDA session is created, but no taps are sent).

Usage:
    python doctor.py            # run all checks
    python doctor.py --glm      # also test the GLM API key (needs internet)
Exit code: 0 = all critical checks passed, 1 = at least one critical FAIL.
"""
from __future__ import annotations

import json
import os
import socket
import subprocess
import sys
import time
import traceback
from dataclasses import dataclass
from datetime import datetime

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)          # so `import ibridge` works

REPORT_LINES: list[str] = []
FAILURES: list[str] = []
WARNINGS: list[str] = []


@dataclass
class Result:
    ok: bool
    detail: str
    hint: str = ""
    warn_only: bool = False


def emit(line: str = ""):
    print(line)
    REPORT_LINES.append(line)


def verdict(name: str, res: Result):
    if res.ok:
        status = "PASS"
    elif res.warn_only:
        status = "WARN"
        WARNINGS.append(name)
    else:
        status = "FAIL"
        FAILURES.append(name)
    emit(f"  [{status}] {name}")
    if res.detail:
        emit(f"         {res.detail}")
    if res.hint and not res.ok:
        emit(f"         fix: {res.hint}")
    emit()


# ---------------------------------------------------------------- checks
def check_python() -> Result:
    v = sys.version_info
    ok = v >= (3, 9)
    return Result(ok, f"Python {v.major}.{v.minor}.{v.micro}",
                  "install Python 3.9+ from python.org (tick 'Add to PATH')")


def check_dependencies() -> Result:
    required = ["requests", "flask", "PIL", "paramiko", "pymobiledevice3"]
    missing, present = [], []
    for mod in required:
        try:
            __import__(mod)
            present.append(mod)
        except Exception:  # noqa: BLE001
            missing.append(mod)
    try:
        __import__("webview")       # pywebview - optional
    except Exception:  # noqa: BLE001
        WARNINGS.append("pywebview (UI will fall back to the browser)")
    detail = f"installed: {', '.join(present)}"
    if missing:
        detail += f"  |  MISSING: {', '.join(missing)}"
    return Result(not missing, detail,
                  "run install.bat  (or: pip install -r requirements.txt)")


def check_usbmux() -> Result:
    try:
        with socket.create_connection(("127.0.0.1", 27015), timeout=3):
            return Result(True, "usbmuxd answered on 127.0.0.1:27015 (Apple driver OK)")
    except OSError as e:
        return Result(False, f"cannot reach usbmuxd: {e}",
                      "install iTunes from https://www.apple.com/itunes/download/win64 "
                      "(NOT the Microsoft Store 'Apple Devices' app), reboot, replug the cable")


def _list_devices() -> list[dict]:
    try:
        proc = subprocess.run([sys.executable, "-m", "pymobiledevice3", "usbmux", "list"],
                              capture_output=True, text=True, timeout=30)
        data = json.loads(proc.stdout or "[]")
        return data if isinstance(data, list) else data.get("devices", [])
    except Exception:  # noqa: BLE001
        return []


def check_device() -> Result:
    devices = _list_devices()
    if not devices:
        return Result(False, "no iPhone visible over USB",
                      "use a DATA cable (not charge-only), unlock the phone, tap "
                      "'Trust this computer'; if it still fails, see check 3")
    first = devices[0] if isinstance(devices[0], dict) else {}
    name = first.get("DeviceName", "?")
    ver = first.get("ProductVersion", "?")
    udid = first.get("SerialNumber", "?")
    detail = f"{name}, iOS {ver}, UDID {udid}"
    if len(devices) > 1:
        detail += f"  (+{len(devices) - 1} more)"
    if str(ver).startswith("17."):
        detail += "   [iOS 17: tunneld may be needed - see check 6]"
    return Result(True, detail)


def check_pairing() -> Result:
    try:
        proc = subprocess.run([sys.executable, "-m", "pymobiledevice3", "lockdown", "info"],
                              capture_output=True, text=True, timeout=30)
    except Exception as e:  # noqa: BLE001
        return Result(False, f"lockdown info crashed: {e}",
                      "replug the cable, unlock the phone, retry")
    combined = (proc.stdout + proc.stderr).lower()
    if proc.returncode == 0:
        return Result(True, "device is paired with this PC")
    if "pair" in combined or "trust" in combined:
        return Result(False, "device is not paired yet",
                      "run:  python -m pymobiledevice3 lockdown pair   -> tap 'Trust' on the phone")
    return Result(False, f"lockdown info failed: {combined[:140]}",
                  "replug the cable, unlock the phone, retry")


def _connect_wda() -> tuple[object, object, str]:
    """Shared helper: bring up a usbmux forward and a WDA client, or raise."""
    from ibridge.tunnel import ConnectionManager
    from ibridge.wda import WdaClient

    cm = ConnectionManager()
    cm.discover_device()
    cm.ensure_paired()
    if not cm._try_usbmux():
        cm.stop()
        raise RuntimeError("usbmux forward could not reach WDA")
    wda = WdaClient(cm.info.wda_base)
    wda.status()
    wda.ensure_session()
    return cm, wda, cm.info.mode


def check_wda() -> Result:
    """Core check: can we reach WebDriverAgent over USB?"""
    from ibridge.tunnel import ConnectionManager
    from ibridge.wda import WdaClient

    cm = ConnectionManager()
    try:
        cm.discover_device()
        cm.ensure_paired()
    except Exception as e:  # noqa: BLE001
        return Result(False, f"device/pairing problem: {e}", "see checks 4-5 above")

    try:
        if cm._try_usbmux():
            info = cm.info
        elif getattr(cm, "_usbmux_forward_up", False):
            # forward works, WDA probably not started - try launching it
            if cm.launch_wda():
                info = cm._info_from_cached()
            else:
                return Result(False, "USB forward OK but WDA is not running on the phone",
                              "tap the 'WebDriverAgent' app icon once on the iPhone (its "
                              "server starts immediately), then re-run doctor")
        else:
            # passive tunneld check - doctor never triggers UAC elevation itself
            tunneld_alive = False
            try:
                import urllib.request
                with urllib.request.urlopen(ConnectionManager.TUNNELD_API, timeout=2) as r:
                    tunneld_alive = bool(r.read(64))
            except Exception:  # noqa: BLE001
                pass
            if tunneld_alive:
                return Result(False, "tunneld is running but WDA is still unreachable",
                              "open the WebDriverAgent app on the phone, then re-run doctor")
            return Result(False, "neither usbmux forwarding nor tunneld could reach WDA",
                          "1) start WebDriverAgent on the phone  2) run tools\\tunnel-admin.bat "
                          "and keep it open  3) re-run doctor")

        wda = WdaClient(info.wda_base)
        wda.status()
        summary = wda.device_summary() or "unknown device"
        wda.ensure_session()
        size = wda.window_size_points()
        mode_line = f"connection mode: {info.mode} ({info.note})"
        emit(f"         {mode_line}")
        return Result(True, f"WDA alive via {info.mode}: {summary}, screen {size[0]}x{size[1]} pt")
    except Exception as e:  # noqa: BLE001
        return Result(False, f"WDA reachable but session failed: {e}",
                      "update the WDA ipa on the phone (README section 4), then re-run doctor")
    finally:
        cm.stop()


def check_clipboard() -> Result:
    try:
        cm, wda, mode = _connect_wda()
    except Exception as e:  # noqa: BLE001
        return Result(False, f"skipped - WDA unreachable ({e})", "fix check 6 first", True)
    try:
        wda.get_clipboard()
        return Result(True, "clipboard endpoints answered (two-way sync ready)")
    except Exception as e:  # noqa: BLE001
        return Result(False, f"clipboard endpoint failed: {e}",
                      "your WDA build may lack clipboard support - update the WDA ipa "
                      "(README section 4). Note: on iOS 15+ the WDA app may need to be in "
                      "the foreground for clipboard WRITES; reads usually work")
    finally:
        cm.stop()


def check_mjpeg() -> Result:
    """Probe the MJPEG stream port; screenshot fallback is fine if missing."""
    from ibridge.tunnel import ConnectionManager

    cm = ConnectionManager()
    found = False
    try:
        if cm._try_usbmux() and cm.info.mjpeg_base:
            url = cm.info.mjpeg_base
            host = url.split("//")[1].split(":")[0]
            port = int(url.rstrip("/").rsplit(":", 1)[1])
            with socket.create_connection((host, port), timeout=3) as s:
                s.settimeout(1.5)
                buf = b""
                deadline = time.time() + 4
                while time.time() < deadline and len(buf) < 262144:
                    try:
                        chunk = s.recv(8192)
                    except socket.timeout:
                        break
                    if not chunk:
                        break
                    buf += chunk
                    if b"\xff\xd8\xff" in buf:      # JPEG start marker
                        found = True
                        break
    except Exception:  # noqa: BLE001
        pass
    finally:
        cm.stop()
    if found:
        return Result(True, "MJPEG video stream is producing JPEG frames")
    return Result(False, "no MJPEG frames received",
                  "this is OK - iBridge automatically falls back to screenshot mode "
                  "(~8 fps); to enable live video, use a WDA ipa that includes the "
                  "MJPEG server (port 9100) and keep both ports forwarded", True)


def check_glm() -> Result:
    key = os.environ.get("ZAI_API_KEY") or os.environ.get("GLM_API_KEY") or ""
    if not key:
        try:
            cfg_path = os.path.join(HERE, "settings.json")
            if os.path.exists(cfg_path):
                with open(cfg_path, encoding="utf-8") as f:
                    key = (json.load(f).get("glm") or {}).get("api_key", "")
        except Exception:  # noqa: BLE001
            pass
    if not key:
        return Result(False, "no GLM API key found (env ZAI_API_KEY or settings.json)",
                      "optional until Phase 3 - get a key at https://z.ai/model-api", True)
    try:
        from openai import OpenAI
    except ImportError:
        return Result(False, "openai package not installed",
                      "pip install 'openai>=1.0'", True)
    model = os.environ.get("GLM_MODEL", "glm-4.6")
    try:
        client = OpenAI(api_key=key, base_url="https://api.z.ai/api/paas/v4/", timeout=30)
        resp = client.chat.completions.create(
            model=model,
            messages=[{"role": "user", "content": "Reply with the single word: ready"}],
            max_tokens=8,
        )
        text = (resp.choices[0].message.content or "").strip()
        return Result(True, f"model {model} answered: {text!r}")
    except Exception as e:  # noqa: BLE001
        return Result(False, f"GLM API call failed: {e}",
                      "check the API key, the model id and your internet connection", True)


# ---------------------------------------------------------------- main
def main() -> int:
    glm = "--glm" in sys.argv
    emit("=" * 64)
    emit("iBridge doctor - step-by-step setup verification")
    emit(f"started: {datetime.now():%Y-%m-%d %H:%M:%S}")
    emit("=" * 64)
    emit()

    checks = [
        ("1/8", "Python version",             check_python, False),
        ("2/8", "Python dependencies",        check_dependencies, False),
        ("3/8", "Apple USB driver (usbmuxd)", check_usbmux, False),
        ("4/8", "iPhone visible over USB",    check_device, False),
        ("5/8", "Pairing / trust",            check_pairing, False),
        ("6/8", "WebDriverAgent reachable",   check_wda, False),
        ("7/8", "Clipboard endpoints",        check_clipboard, False),
        ("8/8", "MJPEG live video stream",    check_mjpeg, False),
    ]
    if glm:
        checks.append(("+", "GLM API (Phase 3)", check_glm, True))

    for idx, name, fn, warn in checks:
        emit(f"[{idx}] {name}")
        try:
            res = fn()
            if warn:
                res.warn_only = True
        except Exception as e:  # noqa: BLE001
            res = Result(False, f"doctor error: {type(e).__name__}: {e}",
                         "report this line from doctor_report.txt")
            traceback.print_exc()
        verdict(name, res)
        if idx == "6/8" and not res.ok:
            emit("  (checks 7-8 need WDA - they will likely fail too, continuing anyway)")
            emit()

    emit("=" * 64)
    if FAILURES:
        emit(f"RESULT: {len(FAILURES)} critical failure(s): {', '.join(FAILURES)}")
    elif WARNINGS:
        emit(f"RESULT: all critical checks passed ({len(WARNINGS)} warning(s): "
             f"{', '.join(WARNINGS)})")
    else:
        emit("RESULT: all checks passed - iBridge is ready (double-click start.bat)")
    emit("=" * 64)

    report_path = os.path.join(HERE, "doctor_report.txt")
    with open(report_path, "w", encoding="utf-8") as f:
        f.write("\n".join(REPORT_LINES) + "\n")
    emit(f"report saved to: {report_path}")
    return 1 if FAILURES else 0


if __name__ == "__main__":
    sys.exit(main())
