"""USB / WDA integration test. No physical device or network access required."""
import base64, io, json, plistlib, socket, struct, subprocess, threading
from pathlib import Path
from PIL import Image

data = io.BytesIO()
Image.new("RGB", (50, 100), "navy").save(data, "PNG")
frame = base64.b64encode(data.getvalue()).decode()
calls = []
def serve(listener):
    while len(calls) < 8:
        c, _ = listener.accept()
        with c, c.makefile("rb") as f:
            n, version, kind, tag = struct.unpack("<IIII", f.read(16))
            req = plistlib.loads(f.read(n-16))
            listing = req["MessageType"] == "ListDevices"
            reply = {"DeviceList":[{"Properties":{"ConnectionType":"USB","DeviceID":7}}]} if listing else {"Number":0}
            raw = plistlib.dumps(reply)
            c.sendall(struct.pack("<IIII", 16+len(raw), 1, 8, tag)+raw)
            if listing:
                continue
            assert req["DeviceID"] == 7
            first = f.readline()
            if not first:
                continue
            assert socket.ntohs(req["PortNumber"]) == 8100
            path = first.split()[1].decode()
            headers = dict(line.decode().strip().split(": ",1) for line in iter(f.readline,b"\r\n"))
            body = json.loads(f.read(int(headers["Content-Length"])) or b"null")
            calls.append((path,body))
            value = {"/screenshot":frame,"/session/abc/window/size":{"width":50,"height":100}}.get(path)
            b = json.dumps({"sessionId":"abc","value":value}).encode()
            if path == "/screenshot":
                c.sendall(b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n%x\r\n"%len(b)+b+b"\r\n0\r\n\r\n")
            else:
                c.sendall(b"HTTP/1.1 200 OK\r\nContent-Length: %d\r\n\r\n"%len(b)+b)

with socket.socket() as sock:
    sock.bind(("127.0.0.1",0))
    sock.listen()
    server = threading.Thread(target=serve,args=(sock,),daemon=True)
    server.start()
    subprocess.run([str(Path("iBridgeUSB.exe").resolve()),"--mock",str(sock.getsockname()[1])],check=True,timeout=25)
    server.join(2)
    assert not server.is_alive()
    assert [p.split("/")[-1] for p,b in calls] == ["session","size","screenshot","tap","touchAndHold","dragfromtoforduration","keys","homescreen"]
    assert calls[3][1] == {"x":5,"y":6}
    assert calls[4][1]["duration"] == 1
    assert calls[5][1]["toY"] == 30
    assert calls[6][1]["value"] == ["č"]
    print("PASS: USB, session, screen, tap, hold, swipe, typing, Home")
