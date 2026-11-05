# iBridge — iPhone → PC over a USB cable

Use your iPhone (works great with a **jailbroken iOS 17.0.3 / Dopamine 3** phone) from your
**Windows PC**: the phone's screen appears live in a desktop window, and you drive it with the
PC's mouse and keyboard — **tap, double-tap, long-press, swipe, scroll, type, home button,
volume, screenshots** — all through the cable. No WiFi needed, no cloud, nothing leaves your PC.

```
┌──────────────┐   USB cable    ┌─────────────────────────────┐
│   iPhone     │◄──────────────►│  Windows PC                 │
│  WebDriver   │   control      │  iBridge desktop window     │
│  Agent app   │───────────────►│  (live stream + input)      │
└──────────────┘  MJPEG video   └─────────────────────────────┘
```

How it works: Apple's official automation stack (**WebDriverAgent**, the same engine Appium
uses) runs on the phone and serves the screen as an MJPEG stream plus an HTTP command API.
iBridge tunnels that over the USB cable (`usbmux`) into a native-feeling desktop window and
translates your mouse/keyboard into taps, swipes and text.

---

## What's new in v1.1 (this update)

- **Clipboard sync** — copy from the PC to the iPhone and back with the new
  **Clip → Phone** / **Clip → PC** toolbar buttons (WDA clipboard endpoints).
- **Preview quality presets** — the toolbar dropdown switches
  framerate / JPEG quality / resolution scale live: Low · Normal · High · Max (60 fps).
- **Pinch-to-zoom** — **Zoom + / Zoom −** buttons send a real two-finger pinch at the
  screen center (uses `wda/pinch`, falls back to Appium's `mobile: pinch`).
- **doctor.py** — a step-by-step self-test that verifies your setup (8 checks) and
  writes `doctor_report.txt`. Double-click `tools\doctor.bat`.
- **`GET /source`** — the accessibility tree over HTTP; the backbone of the upcoming
  AI agent. Full plan: **iBridge_ROADMAP.docx** + **iBridge_TEST_PLAN.xlsx**.

---

## 1. What you get (and what to expect)

| Feature | Behavior |
| --- | --- |
| Live screen | ~10–30 fps over USB (MJPEG; adjustable) |
| Left click | tap |
| Double-click | double-tap |
| Drag with mouse | swipe (executed when you release — no live ghost-finger in v1) |
| Mouse wheel | scroll / flick |
| Right-click | long-press |
| Keyboard | types into whatever text field has focus on the phone (tap the field first) |
| Buttons | Home, Vol+, Vol−, Lock, Screenshot, Fullscreen |
| Clipboard | Clip → Phone / Clip → PC buttons (two-way sync with the phone) |
| Quality | Low / Normal / High / Max presets (framerate, quality, resolution scale) |
| Zoom | Zoom + / Zoom − buttons (pinch gesture at screen center) |
| Latency | input ~30–80 ms, video ~100–250 ms (feels like a fast VNC) |
| Audio over the cable | **not possible on iOS** — see section 7 for the two real options |

---

## 2. PC requirements

- Windows 10 or 11
- **Python 3.10+** — https://www.python.org/downloads/ (tick *"Add python.exe to PATH"*)
- **iTunes** installed from Apple (provides the Apple USB driver):
  https://www.apple.com/itunes/download/win64
  - The Microsoft Store *"Apple Devices"* app alone is **not** enough for iOS 17.0–17.3.1
    tunnels. Having the MS Store app installed too is fine.
- An original (or good quality) **USB data cable** — charge-only cables will not work.

## 3. Phone requirements

- iPhone on iOS 15–17.3.1 (best-tested: iOS 17.0.3 with Dopamine 3, which officially supports
  15.0–17.3.1 on A12–A17 Pro / M1 / M2)
- The **WebDriverAgent** app installed on the phone (one-time, section 4)

---

## 4. One-time phone setup: install WebDriverAgent

WebDriverAgent (WDA) is a small open-source app that exposes the screen stream and accepts
tap/scroll/type commands. It is the industry-standard iOS automation engine (Appium's engine).

Because your phone is jailbroken, this is the easy, permanent route (no 7-day re-signing):

0. **Enable Developer Mode** (iOS 16+ requirement, one time):
   Settings → Privacy & Security → **Developer Mode** → On → let the phone restart.
   Without this, iOS 17 will not run WDA or any PC-launched automation.
1. **Install AppSync Unified** (allows installing the unsigned WDA app):
   - Sileo → Sources → add `https://cydia.akemi.ai/` → install **AppSync Unified**
     (the package is published for rootless/Dopamine; current version 112.x).
2. **Get a WebDriverAgent IPA:**
   - *Option A (no Mac — verified download):* grab the unsigned WDA ipa from
     https://github.com/mocobk/unsigned-wda — file
     `WebDriverAgentRunner-Runner-1.0-unsigned.ipa` (in the repo root). It is built from the
     iOS-Tagent WDA fork and explicitly made for unsigned install — no Xcode needed.
     If its older build lacks MJPEG, iBridge automatically falls back to screenshot polling.
   - *Option B (any Mac, 10 minutes):* build it yourself from
     https://github.com/appium/WebDriverAgent (Product → Build "WebDriverAgentRunner").
     This gives the freshest, most compatible build.
   - *Option C:* another community prebuilt `WebDriverAgent.ipa` — e.g. the one
     shipped in the `shamanec/ios-appium-docker` GitHub repository
     (`WebDriverAgent.ipa`, ~5 MB). Only download IPAs from sources you trust.
   - *Option D (no jailbreak / fallback):* sideload with **Sideloadly**
     (https://sideloadly.io) using any Apple ID — needs the **web** version of
     iTunes + iCloud on Windows; free signatures last 7 days (Sideloadly auto-refreshes),
     and with AppSync installed the app keeps working after expiry.
3. **Copy the IPA to the phone and install:**
   - Plug the phone in, put `WebDriverAgent.ipa` anywhere (iCloud/Filza/AirDrop from PC via
     the Files app), open it with **Filza → Install**, or use
     `pymobiledevice3 apps install WebDriverAgent.ipa` from the PC.
4. **First run:** open the **WebDriverAgent** app once on the phone. Its screen stays mostly
   blank — that is correct. The automation server is now listening.

> iBridge tries to launch WDA automatically on every start; if it can't, it will ask you to
> tap the WDA icon once after a phone reboot.

---

## 5. PC setup

1. Double-click **`install.bat`** — installs Python dependencies and checks for your phone.
2. Double-click **`tools\doctor.bat`** — runs 8 step-by-step checks (driver, pairing, WDA,
   stream, clipboard) and tells you the exact fix for anything red.
3. If the phone is not detected: install iTunes (section 2), plug the phone in, unlock it and
   tap **Trust**, then run `install.bat` again.

## 6. Run it

1. Double-click **`start.bat`**.
2. First run: if the phone asks to *Trust this computer*, accept it; iBridge pairs automatically.
3. A desktop window opens showing your iPhone. If WDA wasn't running, start it as prompted
   (tap the WDA icon on the phone) and iBridge picks it up on the next run or retry.

Browser-only mode (if the desktop window fails on your machine):

```
start.bat --browser
```

Full option list: `start.bat --help` (ports, UDID, framerate, quality, ssh fallback…).

### Performance tuning

- Higher fps: `start.bat --framerate 45 --quality 80`
- Lower CPU: `start.bat --framerate 15 --quality 50`
- With more than one iPhone connected: `start.bat --device <UDID>`
  (find UDIDs with `python -m pymobiledevice3 usbmux list`)

---

## 7. Audio (read this — cable-only audio is a hardware dead end)

You asked for audio over the cable. Honest engineering answer after checking the current
state of things (Nov 2026): **iOS never exposes system audio to a PC over Lightning**, and no
iOS 17 rootless tweak exists that streams system audio over USB. The cable simply has no
audio channel the PC can listen to. The two real-world options are:

1. **Zero-lag hardware route (still "cable"):** a Lightning→3.5 mm dongle on the phone,
   3.5 mm cable into the PC's line-in/mic port. Pure cable, no software, works today,
   ~0 ms latency. (You hear the phone; the PC speakers play it.)
2. **Wireless software route:** the PC as an **AirPlay receiver** — e.g. open-source
   **UxPlay** (also mirrors the screen!) or LonelyScreen/5KPlayer on Windows. On the phone:
   Control Center → *Screen Mirroring* / audio output card → pick the PC. Slight ~0.2–1 s
   lag, but zero cables beyond power.

Everything else in iBridge (video + control) is pure USB as requested.

---

## 8. Troubleshooting

| Symptom | Fix |
| --- | --- |
| "No iPhone found over USB" | Use a data cable; install Apple iTunes (win64); unlock phone + tap Trust; try another USB port (avoid hubs) |
| "Pairing failed" | Unlock phone, keep it awake, accept the Trust popup, set a passcode, re-run |
| "WebDriverAgent is not reachable" | Open the **WebDriverAgent** app on the phone once; if it is not installed do section 4; if you installed it via Sideloadly the bundle id may differ — run `python -m pymobiledevice3 apps list` and pass it with `--wda-bundle <id>` |
| Connects but black screen | WDA built without MJPEG? iBridge falls back to ~8 fps screenshots automatically. For full fps use a current WDA build |
| Stream is laggy | `--framerate 60 --quality 85`; use a USB 3 port; close other iTunes-based apps |
| Typing does nothing | iOS needs a focused text field — click the field on the phone first, then type |
| Clip → Phone has no effect | On iOS 15+ the WDA app may need to be in the foreground for clipboard writes — open the WDA app, press Home, retry; then paste in Notes |
| Zoom + / Zoom − does nothing | Your WDA build lacks the pinch route (`wda/pinch` / `mobile: pinch`) — install a current WDA ipa (section 4); the error appears in the status bar |
| Desktop window does not open | WebView2 is missing: install "Evergreen WebView2 Runtime" from Microsoft, or just use `start.bat --browser` |
| iBridge says to run tunneld | Run `tools\tunnel-admin.bat` (administrator) and keep it open while iBridge runs |
| Two iPhones | Use `--device <UDID>` for each; the UI port can be moved with `--port` |

Manual diagnostics (the same commands iBridge uses):

```
python -m pymobiledevice3 usbmux list
python -m pymobiledevice3 lockdown pair
python -m pymobiledevice3 usbmux forward 8100 8100
# then open http://127.0.0.1:8100/status in a browser
```

---

## 9. Security notes

- The UI server binds to **127.0.0.1 only** — nothing on your network can reach it.
- WDA on the phone, however, accepts connections from anyone who can reach it (WiFi included).
  On untrusted WiFi, close WDA (swipe it away) or disable WiFi while not in use.
- No telemetry, no cloud: all traffic stays on the cable/your PC.

## 10. Roadmap and testing

This tool is being extended in test-gated phases (see **iBridge_ROADMAP.docx** next to this
folder): Phase 2 adds OCR/UI inspection, a file manager and device diagnostics;
Phase 3 adds the AI agent (GLM, OpenAI-compatible provider adapter, with confirmations,
an emergency STOP button and an action limit); Phase 4 adds macros, conditional automation
and memory; Phase 5 adds multi-device and an optional H.264 transport.
Work through **iBridge_TEST_PLAN.xlsx** phase by phase — a phase is closed only when every
critical test passes on the real phone (`python doctor.py` automates most of them).

## 11. Credits

- [pymobiledevice3](https://github.com/doronz88/pymobiledevice3) — USB/tunnel transport
- [appium/WebDriverAgent](https://github.com/appium/WebDriverAgent) — the on-phone engine
- [Flask](https://flask.palletsprojects.com), [pywebview](https://pywebview.flow.dev),
  [Pillow](https://python-pillow.org), [paramiko](https://www.paramiko.org)
