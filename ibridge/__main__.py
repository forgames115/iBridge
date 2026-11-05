"""
iBridge entry point.

    python -m ibridge            # connect + open the desktop window
    python -m ibridge --browser  # use the default browser instead
    python -m ibridge --help     # all options
"""
from __future__ import annotations

import argparse
import sys

from . import APP_NAME, MJPEG_PORT, UI_PORT, WDA_BUNDLE_ID, WDA_PORT, __version__
from .util import log


def parse_args(argv=None):
    p = argparse.ArgumentParser(
        prog="iBridge",
        description="View and control your iPhone from the PC over a USB cable "
                    "(video + tap/scroll/type via WebDriverAgent).",
    )
    p.add_argument("--browser", action="store_true",
                   help="show the UI in the default browser instead of a desktop window")
    p.add_argument("--port", type=int, default=UI_PORT, help="local UI port (default %(default)s)")
    p.add_argument("--device", default="", help="UDID of the iPhone (only needed with >1 device)")
    p.add_argument("--wda-port", type=int, default=WDA_PORT, help="WDA port on the device")
    p.add_argument("--mjpeg-port", type=int, default=MJPEG_PORT, help="WDA MJPEG port on the device")
    p.add_argument("--wda-bundle", default=WDA_BUNDLE_ID, help="WDA bundle id on the phone")
    p.add_argument("--framerate", type=int, default=30, help="requested MJPEG fps (default %(default)s)")
    p.add_argument("--quality", type=int, default=70, help="MJPEG JPEG quality 1-100 (default %(default)s)")
    p.add_argument("--ssh-user", default="mobile", help="ssh username for the ssh fallback (default %(default)s)")
    p.add_argument("--ssh-password", default="", help="ssh password for the fallback route (asked if needed)")
    p.add_argument("--no-open", action="store_true", help="start the backend but do not open any window")
    return p.parse_args(argv)


def main(argv=None) -> int:
    args = parse_args(argv)
    print(f"{APP_NAME} v{__version__} - iPhone -> PC over USB")
    print("-" * 60)

    # 1. device + connection ------------------------------------------------
    from .tunnel import ConnectionManager
    from .wda import WdaClient

    cm = ConnectionManager(
        udid=args.device, wda_port=args.wda_port, mjpeg_port=args.mjpeg_port,
        bundle_id=args.wda_bundle, ssh_user=args.ssh_user, ssh_password=args.ssh_password,
    )
    try:
        info = cm.connect()
    except KeyboardInterrupt:
        print("\naborted")
        return 130
    except Exception as e:  # noqa: BLE001
        log.error("%s", e)
        print("\nSee README.md (troubleshooting section) for the fix for each error above.")
        return 1
    log.info("connected via %s (%s)", info.mode, info.note)

    # 2. WDA session ---------------------------------------------------------
    wda = WdaClient(info.wda_base)
    try:
        wda.status()
        log.info("device: %s", wda.device_summary() or "unknown")
        wda.ensure_session()
    except Exception as e:  # noqa: BLE001
        log.error("WebDriverAgent session failed: %s", e)
        cm.stop()
        return 1
    wda.set_stream_settings(fps=args.framerate, quality=args.quality)

    # 3. local UI server (background thread - app.run blocks) -----------------
    from .server import Bridge, create_app

    bridge = Bridge(wda, cm)
    app = create_app(bridge)
    from threading import Thread

    ui_thread = Thread(
        target=lambda: app.run(host="127.0.0.1", port=args.port, threaded=True,
                               use_reloader=False, debug=False),
        daemon=True,
    )
    ui_thread.start()
    import socket as _socket
    import time as _time
    deadline = _time.time() + 10
    while _time.time() < deadline:
        try:
            with _socket.create_connection(("127.0.0.1", args.port), timeout=0.5):
                break
        except OSError:
            _time.sleep(0.2)
    bridge.start()
    url = f"http://127.0.0.1:{args.port}"
    log.info("UI ready at %s", url)

    # 4. window --------------------------------------------------------------
    exit_code = 0
    try:
        if args.no_open:
            print("Running headless (Ctrl+C to stop)...")
            while True:
                sys.stdout.flush()
                import time
                time.sleep(3600)
        elif args.browser:
            import webbrowser
            webbrowser.open(url)
            print("Browser mode - close this console to quit.")
            try:
                while True:
                    import time
                    time.sleep(3600)
            except KeyboardInterrupt:
                pass
        else:
            from .webview import open_window
            open_window(url)
    except KeyboardInterrupt:
        pass
    except Exception as e:  # noqa: BLE001
        log.error("window error: %s", e)
        exit_code = 1
    finally:
        bridge.frames.stop = True
        cm.stop()
        log.info("bye")
    return exit_code


if __name__ == "__main__":
    sys.exit(main())
