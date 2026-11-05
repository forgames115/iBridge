"""
iBridge - control your (jailbroken) iPhone from your Windows PC over a USB cable.

Video:  WebDriverAgent MJPEG stream over usbmux (pure USB, no WiFi).
Input:  tap / double-tap / long-press / drag / scroll / keyboard via WebDriverAgent.
Audio:  see README section "Audio" (iOS does not expose audio over Lightning).

Requires on the phone: WebDriverAgent app (see README for one-time install).
"""

__version__ = "1.0.0"
APP_NAME = "iBridge"

# Defaults
UI_PORT = 8756          # local web UI (http://127.0.0.1:8756)
WDA_PORT = 8100         # WebDriverAgent HTTP port on the device
MJPEG_PORT = 9100       # WebDriverAgent MJPEG stream port on the device
WDA_BUNDLE_ID = "com.facebook.WebDriverAgentRunner.xctrunner"
