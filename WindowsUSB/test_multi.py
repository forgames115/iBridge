import socket, struct, hashlib, plistlib, subprocess, threading, tempfile
from pathlib import Path
from socketserver import ThreadingTCPServer, StreamRequestHandler

events={1:[],2:[],3:[]}
saved=[]
payload=b'USB test data'*26000

class Mock(StreamRequestHandler):
    def handle(self):
        def read(n):
            data=self.rfile.read(n)
            if len(data)!=n: raise EOFError
            return data
        write=self.wfile.write
        n,_,_,tag=struct.unpack('<4I',read(16))
        m=plistlib.loads(read(n-16))
        listing=m['MessageType']=='ListDevices'
        result={'DeviceList':[{'Properties':{'DeviceID':i,'ConnectionType':'USB'}} for i in events]} if listing else {'Number':0}
        b=plistlib.dumps(result)
        write(struct.pack('<4I',16+len(b),1,8,tag)+b)
        if listing:return
        i=m['DeviceID']
        port=socket.ntohs(m['PortNumber'])
        if port==49171:
            magic,kind,size=struct.unpack('>4sBI',read(9))
            assert (magic,kind,size)==(b'IBP1',3,len(payload))
            assert read(size)==payload
            assert read(32)==hashlib.sha256(payload).digest()
            saved.append(i)
            write(b'\1')
            return
        assert port==5901
        v=b'RFB 003.008\n'
        write(v);assert read(12)==v
        write(b'\1\1');assert read(1)==b'\1'
        write(bytes(4));assert read(1)==b'\1'
        w,h=i*100,i*160
        write(struct.pack('>HH',w,h)+bytes(20))
        read(20);read(12);read(10)
        write(struct.pack('>BBHHHHHi',0,0,1,0,0,w,h,0)+bytes(w*h*4))
        try:
            while True:
                k=read(1)[0]
                if k==3:read(9)
                elif k==5:events[i].append(struct.unpack('>BHH',read(5)))
                else: raise ValueError(k)
        except (EOFError,ConnectionError):pass

with ThreadingTCPServer(('127.0.0.1',0),Mock) as server,tempfile.TemporaryDirectory() as td:
    threading.Thread(target=server.serve_forever,daemon=True).start()
    path=Path(td)/'test.mp4'
    path.write_bytes(payload)
    subprocess.run([str(Path('iBridgeMulti.exe').resolve()),'--test',str(server.server_address[1]),str(path)],check=True,timeout=32)
    server.shutdown()
    for i,ev in events.items():
        assert ev==[(1,25*i,120*i),(0,25*i,120*i)]*(2 if i==1 else 1),events
    assert sorted(saved)==[1,2,3],saved
    print('PASS: 3 displays, grouped and isolated clicks, proportional mapping, parallel uploads and SHA-256')
