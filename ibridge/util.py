"""Small shared helpers: logging, ports, subprocess utilities."""
import logging
import socket
import subprocess
import sys
import time

_LOG_FMT = "%(asctime)s %(levelname)-7s %(message)s"
_log_ready = False


def get_logger(name="ibridge") -> logging.Logger:
    global _log_ready
    logger = logging.getLogger(name)
    if not _log_ready:
        logging.basicConfig(level=logging.INFO, format=_LOG_FMT, stream=sys.stdout)
        _log_ready = True
    return logger


log = get_logger()


def free_port(preferred: int) -> int:
    """Return `preferred` if free, otherwise any free ephemeral port."""
    for port in (preferred, 0):
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
            try:
                s.bind(("127.0.0.1", port))
                return s.getsockname()[1]
            except OSError:
                continue
    raise RuntimeError("no free port found")


def wait_port(host: str, port: int, timeout: float = 8.0) -> bool:
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with socket.create_connection((host, port), timeout=1.0):
                return True
        except OSError:
            time.sleep(0.25)
    return False


def run_cmd(args, timeout: float = 30.0, input_text: str = None):
    """Run a subprocess, return (returncode, stdout, stderr). Never raises."""
    try:
        p = subprocess.run(
            args,
            input=input_text,
            capture_output=True,
            text=True,
            timeout=timeout,
            errors="replace",
        )
        return p.returncode, p.stdout or "", p.stderr or ""
    except FileNotFoundError:
        return 127, "", f"executable not found: {args[0]}"
    except subprocess.TimeoutExpired:
        return 124, "", f"timeout after {timeout}s: {' '.join(map(str, args))}"
    except Exception as e:  # noqa: BLE001 - boundary utility
        return 1, "", f"{type(e).__name__}: {e}"


def popen_detached(args):
    """Start a long-running subprocess; return the Popen handle (or None)."""
    flags = 0
    if sys.platform == "win32":
        flags = subprocess.CREATE_NEW_PROCESS_GROUP
    try:
        return subprocess.Popen(
            args,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=flags,
        )
    except Exception as e:  # noqa: BLE001
        log.error("failed to start %s: %s", args, e)
        return None
