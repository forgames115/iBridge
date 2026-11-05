"""
Connection manager: gets the PC talking to WebDriverAgent on the iPhone.

Strategy chain (first one that answers /status wins):
  1. usbmux-forward  - `pymobiledevice3 usbmux forward LOCAL REMOTE` (pure USB,
     classic route; works on iOS <= 16 always, and for WDA app ports on 17.x).
  2. tunneld         - pymobiledevice3's iOS 17 RemoteXPC tunnel service
     (needed on Windows for some 17.0-17.3.1 setups; runs elevated).
  3. ssh-relay       - jailbreak route: OpenSSH on the phone + TCP relay over
     USB to the phone's localhost (works on every iOS version).

Also knows how to attempt launching the WDA app automatically.
"""
from __future__ import annotations

import json
import shutil
import socket
import subprocess
import sys
import threading
import time
from dataclasses import dataclass, field

import requests

from . import WDA_BUNDLE_ID
from .util import free_port, log, popen_detached, run_cmd, wait_port


@dataclass
class Device:
    udid: str = ""
    name: str = ""
    version: str = ""
    raw: dict = field(default_factory=dict)


@dataclass
class ConnectionInfo:
    mode: str = ""          # "USB (usbmux)", "Tunnel (iOS17)", "SSH-over-USB"
    wda_base: str = ""      # e.g. http://127.0.0.1:8100
    mjpeg_base: str = ""    # e.g. http://127.0.0.1:9100
    note: str = ""


class ConnectionManager:
    def __init__(self, udid: str = "", wda_port: int = 8100, mjpeg_port: int = 9100,
                 bundle_id: str = WDA_BUNDLE_ID, ssh_user: str = "mobile",
                 ssh_password: str = ""):
        self.preferred_udid = udid
        self.wda_port = wda_port
        self.mjpeg_port = mjpeg_port
        self.bundle_id = bundle_id
        self.ssh_user = ssh_user
        self.ssh_password = ssh_password

        self.device: Device | None = None
        self.info = ConnectionInfo()
        self._procs: list[subprocess.Popen] = []
        self._ssh_relay: "SshRelay | None" = None
        self._ssh_transport = None

    # ------------------------------------------------------------ discovery
    def discover_device(self) -> Device:
        rc, out, err = run_cmd([sys.executable, "-m", "pymobiledevice3", "usbmux", "list"])
        devices: list[dict] = []
        if rc == 0 and out.strip():
            try:
                data = json.loads(out)
                devices = data if isinstance(data, list) else data.get("devices", [])
            except ValueError:
                devices = []
        if not devices:
            # python API fallback
            try:
                from pymobiledevice3.usbmux import list_devices as pm3_list
                for d in pm3_list():
                    serial = getattr(d, "serial", "") or ""
                    devices.append({"SerialNumber": serial})
            except Exception as e:  # noqa: BLE001
                log.debug("python-API device listing failed: %s", e)

        if not devices:
            raise RuntimeError(
                "No iPhone found over USB.\n"
                "  - Plug the cable into the PC (data cable, not charge-only)\n"
                "  - Unlock the phone and answer 'Trust this computer'\n"
                "  - Install iTunes from https://www.apple.com/itunes/download/win64\n"
                "    (the Microsoft Store 'Apple Devices' app alone is not enough\n"
                "     for iOS 17.0-17.3.1 tunnels)"
            )

        def udid_of(d: dict) -> str:
            for key in ("SerialNumber", "udid", "UniqueDeviceID", "UniqueChipID"):
                if d.get(key):
                    return str(d[key])
            return ""

        matches = [d for d in devices if udid_of(d)]
        if self.preferred_udid:
            matches = [d for d in matches if udid_of(d) == self.preferred_udid] or matches
        raw = matches[0]
        self.device = Device(
            udid=udid_of(raw),
            name=str(raw.get("DeviceName", "")),
            version=str(raw.get("ProductVersion", "")),
            raw=raw,
        )
        log.info("device: %s iOS %s (%s)", self.device.name or "iPhone",
                 self.device.version or "?", self.device.udid)
        return self.device

    def _cli_dev(self) -> list[str]:
        """Device selector for pymobiledevice3 CLI (only needed w/ >1 device)."""
        if not self.device or not self.device.udid:
            return []
        return ["--udid", self.device.udid]

    def _cli_dev_retry(self, base: list[str]) -> list[list[str]]:
        """Older pymobiledevice3 used --serial instead of --udid."""
        return [base + self._cli_dev(), base + ["--serial", self.device.udid]] if self.device else [base]

    # -------------------------------------------------------------- pairing
    def ensure_paired(self):
        for argv in self._cli_dev_retry([sys.executable, "-m", "pymobiledevice3", "lockdown", "info"]):
            rc, out, err = run_cmd(argv, timeout=20)
            if rc == 0:
                log.info("device is paired")
                return
            combined = (out + err).lower()
            if "no such option" in combined or "invalid" in combined and "--udid" in combined:
                continue  # try alternate flag
            if any(k in combined for k in ("pair", "trust", "lockdown")) and "not" in combined:
                break
            break
        log.info("device not paired yet - run 'pymobiledevice3 lockdown pair' and accept the prompt on the phone...")
        for argv in self._cli_dev_retry([sys.executable, "-m", "pymobiledevice3", "lockdown", "pair"]):
            rc, out, err = run_cmd(argv, timeout=90)
            if rc == 0:
                log.info("pairing succeeded")
                return
            log.info("pair attempt: %s", (out + err).strip().replace("\n", " | ")[:200])
        raise RuntimeError(
            "Pairing failed. Unlock the iPhone, tap 'Trust' when the popup appears, "
            "set the passcode, then re-run iBridge."
        )

    # ------------------------------------------------------- port forwarding
    def _start_forward(self, local: int, remote: int) -> subprocess.Popen:
        cmd = [sys.executable, "-m", "pymobiledevice3", "usbmux", "forward"]
        for variant in self._cli_dev_retry(cmd):
            # dry-run style check is overkill; just launch and verify the port
            p = popen_detached(variant + [str(local), str(remote)])
            if p and wait_port("127.0.0.1", local, timeout=6):
                log.info("usbmux forward 127.0.0.1:%d -> device:%d", local, remote)
                self._procs.append(p)
                return p
            if p:
                p.terminate()
            log.debug("forward attempt with args %s did not come up", variant)
        raise RuntimeError(f"could not start usbmux forward for device port {remote}")

    @staticmethod
    def probe(wda_base: str, timeout: float = 3.0) -> bool:
        try:
            r = requests.get(wda_base.rstrip("/") + "/status", timeout=timeout)
            return r.status_code == 200
        except Exception:  # noqa: BLE001
            return False

    # ------------------------------------------------------------- strategy 1
    def _try_usbmux(self) -> bool:
        try:
            local_wda = free_port(self.wda_port)
            local_mjpeg = free_port(self.mjpeg_port)
            self._start_forward(local_wda, self.wda_port)
            try:
                self._start_forward(local_mjpeg, self.mjpeg_port)
            except RuntimeError as e:
                log.warning("MJPEG forward failed (%s) - falling back to screenshot mode", e)
                local_mjpeg = 0
            wda_base = f"http://127.0.0.1:{local_wda}"
            if self.probe(wda_base):
                self.info = ConnectionInfo(
                    mode="USB (usbmux)",
                    wda_base=wda_base,
                    mjpeg_base=f"http://127.0.0.1:{local_mjpeg}" if local_mjpeg else "",
                    note="classic USB port-forward",
                )
                return True
            log.info("forward is up but WebDriverAgent is not answering yet (probably not started)")
            self._cache(wda_base,
                        f"http://127.0.0.1:{local_mjpeg}" if local_mjpeg else "",
                        "USB (usbmux)", "classic USB port-forward")
            self._usbmux_forward_up = True
            return False
        except RuntimeError as e:
            log.info("usbmux route failed: %s", e)
            return False

    # ------------------------------------------------------------- strategy 2
    TUNNELD_API = "http://127.0.0.1:49151/tunnels"

    def _try_tunneld(self, wait_s: float = 75.0) -> bool:
        """iOS 17.0-17.3.1 on Windows may require `pymobiledevice3 remote tunneld`."""
        def fetch_tunnels():
            try:
                return requests.get(self.TUNNELD_API, timeout=2).json()
            except Exception:  # noqa: BLE001
                return None

        tunnels = fetch_tunnels()
        if tunnels is None:
            log.info("starting 'pymobiledevice3 remote tunneld' (administrator prompt may appear)...")
            if sys.platform == "win32":
                import ctypes
                try:
                    ctypes.windll.shell32.ShellExecuteW(
                        None, "runas", sys.executable,
                        "-m pymobiledevice3 remote tunneld", None, 0)
                except Exception as e:  # noqa: BLE001
                    log.error("UAC elevation failed: %s", e)
            else:
                popen_detached(["sudo", sys.executable, "-m", "pymobiledevice3", "remote", "tunneld"])
            deadline = time.time() + wait_s
            while time.time() < deadline:
                tunnels = fetch_tunnels()
                if tunnels:
                    break
                time.sleep(2)
        if not tunnels:
            log.info("tunneld did not report any tunnels")
            return False

        addr = self._extract_tunnel_address(tunnels)
        if not addr:
            log.info("tunneld is running but no tunnel address found for this device")
            return False
        wda_base = f"http://[{addr}]:{self.wda_port}"
        if self.probe(wda_base):
            self.info = ConnectionInfo(
                mode="Tunnel (iOS17)",
                wda_base=wda_base,
                mjpeg_base=f"http://[{addr}]:{self.mjpeg_port}",
                note="pymobiledevice3 remote tunneld",
            )
            return True
        log.info("tunnel reachable at %s but WDA not answering", addr)
        self._cache(wda_base, f"http://[{addr}]:{self.mjpeg_port}",
                    "Tunnel (iOS17)", "pymobiledevice3 remote tunneld")
        return False

    def _extract_tunnel_address(self, tunnels) -> str | None:
        """tunneld JSON shape may change between versions - parse defensively."""
        items = tunnels if isinstance(tunnels, list) else None
        if items is None and isinstance(tunnels, dict):
            for value in tunnels.values():
                if isinstance(value, list):
                    items = value
                    break
                if isinstance(value, dict):
                    items = [value]
        if not items:
            return None
        udid = self.device.udid if self.device else ""
        for item in items:
            if not isinstance(item, dict):
                continue
            if udid and udid not in json.dumps(item):
                continue
            for key in ("address", "addr", "rsd_address", "tunnel_address"):
                val = item.get(key)
                if isinstance(val, str) and ":" in val:
                    return val
        # last resort: first address-looking string
        for item in items:
            if isinstance(item, dict):
                for value in item.values():
                    if isinstance(value, str) and value.startswith("fd"):
                        return value
        return None

    # ------------------------------------------------------------- strategy 3
    def _try_ssh(self, password: str | None = None) -> bool:
        """Jailbreak fallback: OpenSSH on the phone, relayed over USB."""
        password = password or self.ssh_password
        if not password:
            return False
        try:
            import paramiko
        except ImportError:
            log.info("ssh fallback needs paramiko (pip install paramiko)")
            return False

        local_ssh = free_port(2222)
        try:
            self._start_forward(local_ssh, 22)
        except RuntimeError as e:
            log.info("ssh-over-usb not possible: %s", e)
            return False

        client = paramiko.SSHClient()
        client.set_missing_host_key_policy(paramiko.AutoAddPolicy())
        try:
            client.connect("127.0.0.1", port=local_ssh, username=self.ssh_user,
                           password=password, timeout=8, allow_agent=False,
                           look_for_keys=False)
        except Exception as e:  # noqa: BLE001
            log.info("ssh login failed (%s) - install OpenSSH via Sileo and check the password", e)
            return False
        self._ssh_transport = client.get_transport()

        relay_wda = SshRelay(self._ssh_transport, "127.0.0.1", self.wda_port, free_port(18100))
        relay_mjpeg = SshRelay(self._ssh_transport, "127.0.0.1", self.mjpeg_port, free_port(19100))
        self._ssh_relay = relay_wda
        self._ssh_relay_mjpeg = relay_mjpeg
        for relay in (relay_wda, relay_mjpeg):
            relay.start()

        wda_base = f"http://127.0.0.1:{relay_wda.local_port}"
        if self.probe(wda_base):
            self.info = ConnectionInfo(
                mode="SSH-over-USB",
                wda_base=wda_base,
                mjpeg_base=f"http://127.0.0.1:{relay_mjpeg.local_port}",
                note=f"ssh {self.ssh_user}@phone via usbmux",
            )
            return True
        log.info("ssh tunnel up but WDA still not answering")
        self._cache(wda_base, f"http://127.0.0.1:{relay_mjpeg.local_port}",
                    "SSH-over-USB", f"ssh {self.ssh_user}@phone via usbmux")
        return False

    # ------------------------------------------------------------- helpers
    def _cache(self, wda_base: str, mjpeg_base: str, mode: str, note: str):
        self._wda_base_cached = wda_base
        self._mjpeg_base_cached = mjpeg_base
        self._cached_mode = mode
        self._cached_note = note

    def _info_from_cached(self) -> ConnectionInfo:
        self.info = ConnectionInfo(
            mode=getattr(self, "_cached_mode", "USB (usbmux)"),
            wda_base=self._wda_base_cached,
            mjpeg_base=getattr(self, "_mjpeg_base_cached", ""),
            note=getattr(self, "_cached_note", ""),
        )
        return self.info

    # ------------------------------------------------------------- launching
    def launch_wda(self) -> bool:
        """Try to start the WebDriverAgent app remotely. True if WDA answers."""
        log.info("attempting to launch WebDriverAgent automatically...")
        for argv in self._cli_dev_retry(
            [sys.executable, "-m", "pymobiledevice3", "developer", "dvt", "launch", self.bundle_id]
        ):
            rc, out, err = run_cmd(argv, timeout=40)
            if rc == 0:
                break
            log.debug("dvt launch attempt: %s", (out + err).strip()[:160])
        # tidevice3 (optional, installed separately) can launch xctest bundles too
        if shutil.which("tidevice3"):
            popen_detached(["tidevice3", "xctest", self.bundle_id])

        deadline = time.time() + 20
        while time.time() < deadline:
            if self.probe(self._wda_base_cached, timeout=2):
                return True
            time.sleep(1)
        return False

    # ---------------------------------------------------------------- public
    def connect(self, ssh_password: str | None = None) -> ConnectionInfo:
        if not self.device:
            self.discover_device()
        self.ensure_paired()

        if self._try_usbmux():
            return self.info

        # Classic USB forwarding works but WDA is not answering -> the app is
        # simply not started. Try to launch it ourselves before escalating to
        # the heavier tunnel/ssh fallbacks (which can pop a UAC prompt).
        if getattr(self, "_usbmux_forward_up", False):
            if self.launch_wda():
                return self._info_from_cached()
            raise RuntimeError(
                "WebDriverAgent is not running on the phone.\n"
                "Fix: unlock the iPhone and tap the 'WebDriverAgent' app icon once\n"
                "(its server starts immediately), then run iBridge again.\n"
                "Not installed yet? Follow README section 4 (one-time setup)."
            )

        # Classic forwarding unavailable (some iOS 17 configurations) -> tunnel.
        if self._try_tunneld():
            return self.info
        if self._try_ssh(ssh_password):
            return self.info

        # A transport came up but WDA was still down while probing - launch now.
        if getattr(self, "_wda_base_cached", None) and self.launch_wda():
            return self._info_from_cached()

        raise RuntimeError(
            "WebDriverAgent is not reachable.\n"
            " 1. Make sure the WebDriverAgent app is installed (README section 4).\n"
            " 2. Open the WebDriverAgent app on the phone once (server starts).\n"
            " 3. Run tools\\tunnel-admin.bat and keep it open, then start iBridge again.\n"
            " 4. Jailbreak fallback: install OpenSSH on the phone (Sileo) and use\n"
            "    start.bat --ssh-password <password>."
        )

    def stop(self):
        for p in self._procs:
            try:
                p.terminate()
            except Exception:  # noqa: BLE001
                pass
        self._procs.clear()
        if self._ssh_relay:
            self._ssh_relay.stop()
        if getattr(self, "_ssh_relay_mjpeg", None):
            self._ssh_relay_mjpeg.stop()
        if self._ssh_transport:
            try:
                self._ssh_transport.close()
            except Exception:  # noqa: BLE001
                pass


class SshRelay(threading.Thread):
    """Local TCP relay forwarding connections through an ssh channel to the phone."""

    def __init__(self, transport, target_host: str, target_port: int, local_port: int):
        super().__init__(daemon=True)
        self.transport = transport
        self.target = (target_host, target_port)
        self.local_port = local_port
        self.server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self.server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.server.bind(("127.0.0.1", local_port))
        self.server.listen(8)
        self._stop = False

    def run(self):
        while not self._stop:
            try:
                client, _ = self.server.accept()
            except OSError:
                break
            threading.Thread(target=self._pump, args=(client,), daemon=True).start()

    def _pump(self, client: socket.socket):
        try:
            chan = self.transport.open_channel(
                "direct-tcpip", self.target, ("127.0.0.1", 0))
        except Exception:  # noqa: BLE001
            client.close()
            return

        def eastbound():
            try:
                while True:
                    data = client.recv(16384)
                    if not data:
                        break
                    chan.sendall(data)
            except Exception:  # noqa: BLE001
                pass
            finally:
                try:
                    chan.close()
                except Exception:  # noqa: BLE001
                    pass

        westbound = threading.Thread(target=self._west, args=(chan, client), daemon=True)
        westbound.start()
        eastbound()

    def _west(self, chan, client):
        try:
            while True:
                data = chan.recv(16384)
                if not data:
                    break
                client.sendall(data)
        except Exception:  # noqa: BLE001
            pass
        finally:
            try:
                client.close()
            except Exception:  # noqa: BLE001
                pass

    def stop(self):
        self._stop = True
        try:
            self.server.close()
        except Exception:  # noqa: BLE001
            pass
