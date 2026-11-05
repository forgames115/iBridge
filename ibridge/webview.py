"""Desktop window wrapper (pywebview) with a plain-browser fallback."""
from __future__ import annotations

import threading

from .util import log


def open_window(url: str, width: int = 460, height: int = 940):
    """Open a native-looking desktop window. Falls back to the default browser."""
    try:
        import webview  # pywebview
    except Exception as e:  # noqa: BLE001
        log.warning("pywebview unavailable (%s) - opening the default browser instead", e)
        return _browser(url)

    try:
        window = webview.create_window(
            "iBridge - iPhone over USB",
            url,
            width=width, height=height,
            min_size=(380, 620), resizable=True,
        )
        webview.start()
        return window
    except Exception as e:  # noqa: BLE001
        log.warning("desktop window failed (%s) - opening the default browser instead", e)
        return _browser(url)


def _browser(url: str):
    import webbrowser
    webbrowser.open(url)
    try:
        while True:
            threading.Event().wait(3600)
    except KeyboardInterrupt:
        pass
