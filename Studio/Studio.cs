using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Windows.Forms;

using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
partial class MultiBridge : Form {
    static int muxPort=27015;
    static byte[] Read(Stream s,int n) {
        if(n<0||n>32000000) throw new IOException("Invalid length");
        byte[] b=new byte[n];
        for(int i=0;i<n;) {int k=s.Read(b,i,n-i); if(k==0) throw new EndOfStreamException(); i+=k;}
        return b;
    }
    static XElement Mux(TcpClient c,string msg) {
        c.Connect(IPAddress.Loopback,muxPort);
        c.ReceiveTimeout=c.SendTimeout=10000;
        var s=c.GetStream();
        var data=Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?><plist version=\"1.0\"><dict><key>ProgName</key><string>iBridge</string><key>ClientVersionString</key><string>iBridge</string><key>kLibUSBMuxVersion</key><integer>3</integer><key>MessageType</key>"+msg+"</dict></plist>");
        var w=new BinaryWriter(s);
        w.Write(data.Length+16); w.Write(1); w.Write(8); w.Write(1); w.Write(data);
        int n=BitConverter.ToInt32(Read(s,16),0);
        return XElement.Parse(Encoding.UTF8.GetString(Read(s,n-16)));
    }
    static string Value(XElement el,string key) {
        var k=el.Elements("key").FirstOrDefault(x=>x.Value==key);
        return k==null?"":k.ElementsAfterSelf().First().Value;
    }
    static TcpClient Open(int id,int port){
        var c=new TcpClient();
        try {
            var r=Mux(c,"<string>Connect</string><key>DeviceID</key><integer>"+id+"</integer><key>PortNumber</key><integer>"+(ushort)IPAddress.HostToNetworkOrder((short)port)+"</integer>");
            if(Value(r.Element("dict"),"Number")!="0") throw new IOException("Port "+port+" je zatvorený.");
            return c;
        } catch { c.Close(); throw; }
    }

    static int[] Devices(){
        using(var c=new TcpClient())return Mux(c,"<string>ListDevices</string>").Descendants("dict")
            .Where(x=>Value(x,"ConnectionType")=="USB").Select(x=>int.Parse(Value(x,"DeviceID"))).OrderBy(x=>x).ToArray();
    }
    static int U(byte[] b,int i){return b[i]*256+b[i+1];}
    static byte Hi(int n){return (byte)(n>>8);}
    static byte Lo(int n){return (byte)n;}
    static Bitmap Canvas(int w,int h,bool fast){
        if(w<1||h<1||w*h<1||(long)w*h>16000000)throw new IOException("Rozlíšenie");
        return new Bitmap(w,h,fast?PixelFormat.Format16bppRgb565:PixelFormat.Format32bppRgb);
    }
    static Point Project(PointF p,int w,int h){
        return new Point(Math.Max(0,Math.Min(w-1,(int)(p.X*w))),Math.Max(0,Math.Min(h-1,(int)(p.Y*h))));
    }
    static byte[] Pointer(int mask,PointF p,int w,int h){
        Point q=Project(p,w,h);
        return new byte[]{5,(byte)mask,Hi(q.X),Lo(q.X),Hi(q.Y),Lo(q.Y)};
    }
    static void Upload(int id,string file){
        string ext=Path.GetExtension(file).ToLowerInvariant().TrimStart('.');
        int type=Array.IndexOf(new[]{"jpg","png","heic","mp4","mov","m4v"},ext=="jpeg"?"jpg":ext);
        using(var f=File.OpenRead(file)){
            if(type<0||f.Length<1||f.Length>int.MaxValue)throw new IOException("Nepodporovaný formát alebo veľkosť");
            using(var c=Open(id,49171))
            using(var hash=SHA256.Create()){
                c.SendTimeout=30000;c.ReceiveTimeout=180000;
                var s=c.GetStream();int n=(int)f.Length;
                byte[] h={73,66,80,49,(byte)type,Lo(n>>24),Lo(n>>16),Hi(n),Lo(n)};
                s.Write(h,0,h.Length);
                var b=new byte[262144];int k;
                while((k=f.Read(b,0,b.Length))>0){hash.TransformBlock(b,0,k,null,0);s.Write(b,0,k);}
                hash.TransformFinalBlock(b,0,0);s.Write(hash.Hash,0,32);
                if(s.ReadByte()!=1)throw new IOException("Fotky nepotvrdili uloženie");
            }
        }
    }
    partial class Phone:Form{
        internal int id;
        MultiBridge host;
        PictureBox box=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};
        NetworkStream net;
        TcpClient client;
        volatile bool closed;
        internal volatile bool ready;
        internal int w,h;
        readonly object sync=new object();
        readonly Queue<byte[]> commands=new Queue<byte[]>();
        bool sending;
        List<Phone> held;
        PointF last;
        int mask;
        internal bool fast;
        internal volatile int frames,received;
        internal bool navigating;
        volatile int previewWidth=400;
        void AddNavigation(){
            var bar=new TableLayoutPanel{Dock=DockStyle.Bottom,Height=44,RowCount=1,ColumnCount=3,Padding=new Padding(3),BackColor=Color.FromArgb(16,17,21)};
            string[] labels={"Späť","Domov","Apky"};
            for(int j=0;j<3;j++){
                int action=j;
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                var button=new Button{Text=labels[j],Font=new Font("Segoe UI",9),TabStop=false,Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=Color.FromArgb(40,43,50)};
                button.FlatAppearance.BorderSize=0;
                button.Click+=(s,e)=>{box.Focus();host.Human(this);Navigate(action);};
                bar.Controls.Add(button,j,0);
            }
            Controls.Add(bar);
            MinimumSize=new Size(220,280);
            box.Resize+=(s,e)=>previewWidth=Math.Max(200,Math.Min(1000,box.Width));
        }
        internal async void Navigate(int action){
            if(!ready||closed||held!=null)return;
            var targets=host.Targets(this);
            if(targets.Any(p=>p.navigating||p.held!=null))return;
            foreach(var p in targets)p.navigating=true;
            Action<int,float,float> point=(button,x,y)=>{
                foreach(var d in targets)d.Send(Pointer(button,new PointF(x,y),d.w,d.h));
            };
            try{
                if(action==0){
                    point(1,0,.50f);
                    for(int step=1;step<=12;step++){
                        await Task.Delay(14);
                        point(1,.74f*step/12,.50f);
                    }
                    point(0,.74f,.50f);
                }else{
                    for(int i=0;i<(action==2?2:1);i++){
                        if(i!=0)await Task.Delay(85);
                        point(4,.5f,.5f);
                        await Task.Delay(55);
                        point(0,.5f,.5f);
                    }
                }
            }finally{foreach(var d in targets)d.navigating=false;}
        }
        readonly MemoryStream compressed=new MemoryStream();
        System.IO.Compression.DeflateStream inflater;
        byte[] scratch=new byte[0];
        void RectangleData(Bitmap bmp,int x,int y,int a,int b,int enc){
            int bytes=fast?2:4, stride=checked(a*bytes), len=checked(stride*b);
            Stream source=net;
            if(enc==6){
                int size=Number();
                if(size<=0||size>34000000)throw new IOException("Zlib length");
                // RFB keeps a single zlib stream across rectangles. Preserve any unread tail.
                int tail=(int)(compressed.Length-compressed.Position);
                if(tail>8192)throw new IOException("Zlib tail");
                if(tail>0)Buffer.BlockCopy(compressed.GetBuffer(),(int)compressed.Position,compressed.GetBuffer(),0,tail);
                compressed.SetLength(size+tail);
                Fill(net,compressed.GetBuffer(),tail,size);
                compressed.Position=0;
                if(inflater==null){
                    int cmf=compressed.ReadByte(),flg=compressed.ReadByte();
                    if((cmf&15)!=8||flg<0||(cmf*256+flg)%31!=0||(flg&32)!=0)throw new IOException("Zlib header");
                    inflater=new System.IO.Compression.DeflateStream(compressed,System.IO.Compression.CompressionMode.Decompress,true);
                }
                source=inflater;
            }
            if(scratch.Length<len)scratch=new byte[len];
            Fill(source,scratch,0,len);
            var area=bmp.LockBits(new Rectangle(x,y,a,b),ImageLockMode.WriteOnly,bmp.PixelFormat);
            try{
                if(area.Stride==stride)Marshal.Copy(scratch,0,area.Scan0,len);
                else for(int row=0;row<b;row++)Marshal.Copy(scratch,row*stride,IntPtr.Add(area.Scan0,row*area.Stride),stride);
            }finally{bmp.UnlockBits(area);}
        }
        static void Fill(Stream s,byte[] buf,int offset,int size){
            while(size>0){int k=s.Read(buf,offset,size);if(k==0)throw new EndOfStreamException();offset+=k;size-=k;}
        }
        internal Phone(MultiBridge parent,int number){
            host=parent;id=number;Text="USB "+id+"  •  pripájam";
            ClientSize=new Size(325,Math.Min(620,Screen.PrimaryScreen.WorkingArea.Height-95));
            Controls.Add(box);AddNavigation();KeyPreview=true;EnablePaste();
            box.MouseDown+=(o,e)=>{
                if(!ready||held!=null||!Position(e.Location,out last))return;
                host.Human(this);
                if(e.Button==MouseButtons.Middle){if(e.Clicks==2)Navigate(2);return;}
                if(e.Button!=MouseButtons.Left&&e.Button!=MouseButtons.Right)return;
                if(host.Targets(this).Any(d=>d.navigating))return;
                held=host.Targets(this);mask=e.Button==MouseButtons.Right?4:1;
                box.Capture=true;Broadcast(mask);
            };
            box.MouseMove+=(o,e)=>{PointF p;if(held!=null&&Position(e.Location,out p)){last=p;Broadcast(mask);}};
            box.MouseUp+=(o,e)=>Release();
            box.MouseCaptureChanged+=(o,e)=>{if(!box.Capture)Release();};
            Deactivate+=(o,e)=>Release();
            box.MouseWheel+=(o,e)=>{host.Human(this);PointF p;if(ready&&held==null&&!host.Targets(this).Any(d=>d.navigating)&&Position(e.Location,out p))
                foreach(var d in host.Targets(this)){d.Send(Pointer(e.Delta>0?8:16,p,d.w,d.h));d.Send(Pointer(0,p,d.w,d.h));}};
            box.MouseEnter+=(o,e)=>{if(ContainsFocus)box.Focus();};
            KeyPress+=(o,e)=>{
                host.Human(this);int key=e.KeyChar;
                if(navigating)return;
                if(key==13)key=0xff0d;else if(key==8)key=0xff08;else if(key<32)return;
                else if(key>255)key|=0x1000000;
                foreach(var d in host.Targets(this))foreach(byte down in new byte[]{1,0})
                    d.Send(new byte[]{4,down,0,0,Lo(key>>24),Lo(key>>16),Hi(key),Lo(key)});
                e.Handled=true;
            };
            FormClosing+=(o,e)=>{Release();closed=true;ready=false;if(client!=null)client.Close();if(box.Image!=null)box.Image.Dispose();var drop=Interlocked.Exchange(ref pending,null);if(drop!=null)drop.Dispose();};
            Shown+=async(o,e)=>{
                string status=await Task.Run(()=>StreamPhone());
                if(!closed){Text="USB "+id+"  •  "+status;host.Note(Text);box.Visible=false;}
            };
        }
        bool Position(Point q,out PointF p){
            double scale=Math.Min((double)box.Width/w,(double)box.Height/h);
            p=new PointF((float)(.5+(q.X-box.Width*.5)/(w*scale)),(float)(.5+(q.Y-box.Height*.5)/(h*scale)));
            return p.X>=0&&p.X<1&&p.Y>=0&&p.Y<1;
        }
        void Broadcast(int buttons){foreach(var d in held)d.Send(Pointer(buttons,last,d.w,d.h));}
        internal void Release(){if(held==null)return;Broadcast(0);held=null;box.Capture=false;}
        void Write(byte[] data){lock(sync)net.Write(data,0,data.Length);}
        void Send(byte[] packet){
            if(!ready||closed)return;
            lock(commands){
                if(commands.Count>250){client.Close();return;}
                commands.Enqueue(packet);if(sending)return;sending=true;
            }
            Task.Run(()=>{
                try{while(true){
                    byte[] data;
                    lock(commands){if(commands.Count==0){sending=false;return;}data=commands.Dequeue();}
                    Write(data);
                }}catch{client.Close();}
            });
        }
        byte[] Take(int n){return Read(net,n);}
        int Number(){return IPAddress.NetworkToHostOrder(BitConverter.ToInt32(Take(4),0));}
        void Handshake(string password){
            if(Encoding.ASCII.GetString(Take(12))!="RFB 003.008\n")throw new IOException("Vyžaduje RFB 3.8");
            Write(Encoding.ASCII.GetBytes("RFB 003.008\n"));
            var types=Take(Take(1)[0]);
            if(types.Contains((byte)2)){
                if(String.IsNullOrEmpty(password))throw new IOException("Zadaj VNC heslo a otvor okno znova");
                Write(new byte[]{2});
                byte[] key=Encoding.ASCII.GetBytes(password.PadRight(8).Substring(0,8));
                for(int i=0;i<8;i++){int v=key[i];key[i]=0;for(int j=0;j<8;j++){key[i]=(byte)(key[i]*2+(v&1));v>>=1;}}
                using(var des=DES.Create()){
                    des.Mode=CipherMode.ECB;des.Padding=PaddingMode.None;des.Key=key;
                    using(var cipher=des.CreateEncryptor())Write(cipher.TransformFinalBlock(Take(16),0,16));
                }
            }else if(types.Contains((byte)1))Write(new byte[]{1});else throw new IOException("VNC autentifikácia");
            if(Number()!=0)throw new IOException("Heslo odmietnuté");
            Write(new byte[]{1});var init=Take(20);w=U(init,0);h=U(init,2);Take(Number());
            if(fast){
                Write(new byte[]{0,0,0,0,16,16,0,1,0,31,0,63,0,31,11,5,0,0,0,0});
                Write(new byte[]{2,0,0,4,0,0,0,6,0,0,0,0,255,255,255,33,255,255,255,1});
                return;
            }
            Write(new byte[]{0,0,0,0,32,24,0,1,0,255,0,255,0,255,16,8,0,0,0,0});
            Write(new byte[]{2,0,0,2,0,0,0,0,255,255,255,33});
        }
        void Request(bool incremental){Write(new byte[]{3,(byte)(incremental?1:0),0,0,0,0,Hi(w),Lo(w),Hi(h),Lo(h)});}
        string StreamPhone(){
            Bitmap bmp=null;
            try{
                client=Open(id,5901);if(closed)return "Zatvorené";
                net=client.GetStream();client.NoDelay=true;
                Handshake(secret);secret=null;
                bmp=Canvas(w,h,fast);Request(false);client.ReceiveTimeout=0;
                while(!closed){
                    int kind=Take(1)[0];
                    if(kind==2)continue;
                    if(kind==3){Take(3);Take(Number());continue;}
                    if(kind!=0)throw new IOException("RFB správa "+kind);
                    int count=U(Take(3),1);bool resize=false;
                    while(count-->0){
                        var r=Take(8);int x=U(r,0),y=U(r,2),a=U(r,4),b=U(r,6),enc=Number();
                        if(enc==-223){ready=false;bmp.Dispose();w=a;h=b;bmp=Canvas(w,h,fast);resize=true;continue;}
                        if((enc!=0&&enc!=6)||x+a>w||y+b>h||a*b==0)throw new IOException("RFB obdĺžnik");
                        RectangleData(bmp,x,y,a,b,enc);
                    }
                    Request(!resize&&!benchmark);
                    if(!resize&&!closed){
                        if(closed)break;
                        int sw=Math.Min(w,highDetail?960:previewWidth);
                        var img=new Bitmap(sw,Math.Max(1,h*sw/w),PixelFormat.Format32bppRgb);
                        using(var g=Graphics.FromImage(img)){
                            g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                            g.DrawImage(bmp,0,0,img.Width,img.Height);
                        }
                        received++;PublishFrame(img);
                    }

                }
                return "Odpojené";
            }catch(Exception e){return e.Message;}
            finally{if(inflater!=null)inflater.Dispose();compressed.Dispose();ready=false;secret=null;if(bmp!=null)bmp.Dispose();if(client!=null)client.Close();}
        }
        internal void TestTap(){var point=new PointF(.25f,.75f);Send(Pointer(1,point,w,h));Send(Pointer(0,point,w,h));}
        internal string secret;
    }

    List<Phone> phones=new List<Phone>();
    CheckedListBox list=new CheckedListBox{CheckOnClick=true,Left=18,Top=56,Width=400,Height=118,BorderStyle=BorderStyle.None,BackColor=Color.FromArgb(34,48,69),ForeColor=Color.White};
    CheckBox group=new CheckBox{Left=18,Top=182,Width=396,Height=33,Text="Spoločné ovládanie označených telefónov",Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat};
    TextBox password=new TextBox{UseSystemPasswordChar=true,Left=215,Top=228,Width=200,MaxLength=8};
    Label note=new Label{Left=18,Top=400,Width=400,Height=105};
    static bool benchmark,readcheck;
    CheckBox speed=new CheckBox{Left=18,Top=363,Width=402,Height=30,Checked=true,Text="Rýchly prenos  •  16-bit + kompresia"};
    Button upload, filza;
    static void CopyUSB(int id,string file){
        var start=new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Python\Python312\python.exe"),
            "-I -X utf8 - "+id+" \""+file+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(!File.Exists(start.FileName))throw new IOException("Chýba Python 3.12 s pymobiledevice3.");
        using(var proc=Process.Start(start)){
            var error=proc.StandardError.ReadToEndAsync();
            proc.StandardInput.WriteLine(@"import asyncio, hashlib, sys, uuid
from pathlib import Path
from pymobiledevice3.usbmux import list_devices
from pymobiledevice3.lockdown import create_using_usbmux
from pymobiledevice3.services.afc import AfcService

async def send():
    device = next((d for d in await list_devices() if d.connection_type == 'USB' and d.devid == int(sys.argv[1])), None)
    if not device:
        raise RuntimeError('USB disconnected')
    f = Path(sys.argv[2])
    if not f.is_file() or f.stat().st_size == 0:
        raise RuntimeError('Empty file')
    async with await create_using_usbmux(serial=device.serial, connection_type='USB', autopair=False) as lock:
        async with AfcService(lock) as afc:
            folder='/Downloads/iBridge/'
            if not await afc.exists(folder[:-1]):
                await afc.makedirs(folder[:-1])
            tmp=folder+uuid.uuid4().hex+'.part'
            h=hashlib.sha1()
            try:
                handle=await afc.fopen(tmp,'w')
                try:
                    with f.open('rb') as src:
                        while block:=src.read(1024*1024):
                            h.update(block)
                            await afc.fwrite(handle,block)
                finally:
                    await afc.fclose(handle)
                if h.digest()!=await afc.get_file_hash(tmp):
                    raise RuntimeError('Checksum mismatch')
                dest=folder+f.name
                if await afc.exists(dest):
                    dest=folder+f.stem+'-'+uuid.uuid4().hex[:10]+f.suffix
                await afc.rename(tmp,dest)
                print('OK')
            except Exception:
                if await afc.exists(tmp):
                    await afc.rm_single(tmp)
                raise

asyncio.run(send())");
            proc.StandardInput.Close();
            var response=proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            if(proc.ExitCode!=0||response.Trim()!="OK"){
                string reason=error.Result.Trim().Split('\n').LastOrDefault()??"";
                throw new IOException("Prenos zlyhal. "+reason.Substring(0,Math.Min(72,reason.Length)));
            }
        }
    }
    void Note(string message){note.Text=message;}
    List<Phone> Targets(Phone source){
        var ids=list.CheckedItems.Cast<int>().ToArray();
        if(!group.Checked||!ids.Contains(source.id))return new List<Phone>{source};
        var peers=phones.Where(p=>p.ready&&ids.Contains(p.id)&&(p.w>p.h)==(source.w>source.h)).ToList();
        if(peers.Count!=ids.Length){Note("Skupina pozastavená. Skontroluj pripojenie a orientáciu všetkých označených telefónov.");return new List<Phone>();}
        return peers;
    }
    Button Add(string text,int x,int y,int width,Action run){
        Button b=new Button{Text=text,Left=x,Top=y,Width=width,Height=37,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(40,43,50)};
        b.FlatAppearance.BorderSize=0;b.Click+=(o,e)=>run();Controls.Add(b);return b;
    }
    void Scan(){
        group.Checked=false;
        try{
            int[] ids=Devices();
            Detect(ids);
            foreach(var p in phones.ToArray())if(!ids.Contains(p.id))p.Close();
            list.Items.Clear();foreach(int id in ids)list.Items.Add(id,ids.Length==1);
            Note(ids.Length==0?"Pripoj iPhone dátovým káblom.":"Filza  /var/mobile/Media/Downloads/iBridge\r\nFotky  •  iBridge Photos sa otvorí cez živý obraz.");
        }catch(Exception e){Note(e.Message);}
    }
    void ShowPhones(){
        var ids=list.CheckedItems.Cast<int>().ToArray();
        if(ids.Length==0){Note("Označ aspoň jeden iPhone.");return;}
        var rect=Screen.FromControl(this).WorkingArea;
        int cw=Math.Min(375,Math.Max(220,(rect.Width-450)/ids.Length));
        int i=0;
        foreach(int id in ids){
            var old=phones.FirstOrDefault(item=>item.id==id);
            if(old!=null&&old.ready&&(ids.Length==1||old.TopLevel)){old.WindowState=FormWindowState.Normal;if(old.TopLevel)old.Activate();else old.BringToFront();i++;continue;}
            if(old!=null)old.Close();
            var p=new Phone(this,id){fast=speed.Checked,secret=password.Text,StartPosition=FormStartPosition.Manual};
            p.SetBounds(rect.Left+445+i*cw,rect.Top,cw,Math.Min(rect.Height,cw*2+76));
            p.FormClosed+=(s,e)=>phones.Remove(p);phones.Add(p);if(ids.Length==1 && muxPort==27015 && !benchmark && !separate){
                p.TopLevel=false;p.FormBorderStyle=FormBorderStyle.None;p.Dock=DockStyle.Fill;
                screen.Controls.Add(p);p.Show();p.BringToFront();
            }else p.Show(this);i++;
        }
        password.Clear();
    }
    async void Import(bool local){
        var ids=list.CheckedItems.Cast<int>().ToArray();
        if(ids.Length==0){Note("Označ cieľové telefóny.");return;}
        using(var pick=new OpenFileDialog{Multiselect=true,Title=(local?"Filza • USB ":"Odoslať do Fotiek • USB ")+String.Join(", ",ids),Filter=local?"Súbory|*.*":"Fotky a videá|*.jpg;*.jpeg;*.png;*.heic;*.mov;*.mp4;*.m4v"}){
            if(pick.ShowDialog()!=DialogResult.OK)return;
            var files=pick.FileNames;
            filza.Enabled=upload.Enabled=false;Note(local?"Prenášam do Filzy…":"Prenášam do Fotiek…");
            try{
                var results=await Task.WhenAll(ids.Select(async id=>{
                    try{
                        if(!local)await ReadyPhotos(id);
                        return await Task.Run(()=>{
                    int n=0;
                    try{foreach(string file in files){if(local)CopyUSB(id,file);else Upload(id,file);n++;}return "USB "+id+": uložených "+n;}
                    catch(Exception ex){return "USB "+id+" ("+n+"/"+files.Length+"): "+ex.Message;}
                });}catch(Exception err){return "USB "+id+" • "+err.Message;}}));
                Note((local?"Filza  /var/mobile/Media/Downloads/iBridge\r\n":"")+String.Join(Environment.NewLine,results));
            }finally{filza.Enabled=upload.Enabled=true;}
        }
    }
    bool separate;
    Panel screen=new Panel{BackColor=Color.FromArgb(7,8,10)};
    void Title(string text,int x,int y,int width,int size,Color color){
        Controls.Add(new Label{Text=text,Left=x,Top=y,Width=width,Height=size+20,Font=new Font("Segoe UI Semibold",size),ForeColor=color});
    }
    void Dashboard(){
        var mint=Color.FromArgb(87,227,181);
        ClientSize=new Size(1090,696);MinimumSize=new Size(945,647);
        FormBorderStyle=FormBorderStyle.Sizable;MaximizeBox=true;StartPosition=FormStartPosition.CenterScreen;
        foreach(var c in Controls.OfType<Label>().Where(c=>c!=note))c.Visible=false;
        var buttons=Controls.OfType<Button>().ToArray();
        foreach(var b in buttons){b.Cursor=Cursors.Hand;b.FlatAppearance.MouseOverBackColor=Color.FromArgb(47,102,88);}
        Title("iBridge",22,13,142,21,Color.White);
        Title("STUDIO   /   USB",172,27,175,9,mint);
        Title("Zariadenia",22,85,191,13,Color.White);
        buttons[0].SetBounds(244,80,127,35);
        list.SetBounds(22,134,349,112);list.Font=new Font("Segoe UI",9);list.BackColor=Color.FromArgb(26,28,33);
        group.SetBounds(22,258,349,40);group.Text="Spoločné ovládanie";group.TextAlign=ContentAlignment.MiddleCenter;
        group.FlatAppearance.BorderColor=Color.FromArgb(63,68,77);
        Title("Heslo VNC",22,318,143,10,Color.Silver);
        password.SetBounds(165,315,206,30);password.BackColor=list.BackColor;password.ForeColor=Color.White;password.BorderStyle=BorderStyle.FixedSingle;
        speed.SetBounds(22,357,349,31);speed.Text="Rýchly prenos obrazu";
        buttons[1].SetBounds(22,408,349,44);buttons[1].Text="Pripojiť vybrané";buttons[1].BackColor=Color.FromArgb(15,116,91);
        buttons[2].SetBounds(200,460,171,38);buttons[2].Text="Odpojiť";
        Add("Samostatné okná",22,460,170,()=>{
            foreach(var p in phones.Where(z=>!z.TopLevel).ToArray())p.Close();
            separate=true;try{ShowPhones();}finally{separate=false;}
        });
        Title("Stav pripojenia",22,523,315,10,mint);
        note.SetBounds(22,555,349,114);note.ForeColor=Color.Silver;note.Font=new Font("Segoe UI",9);
        screen.SetBounds(392,14,350,666);screen.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom;
        screen.Controls.Add(new Label{Text="Živý obraz\n\nVyber iPhone a klikni na Pripojiť.",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Color.Silver});
        Controls.Add(screen);
        Title("Prenos médií",764,85,296,13,Color.White);
        upload.SetBounds(764,134,302,44);upload.BackColor=Color.FromArgb(15,116,91);
        filza.SetBounds(764,187,302,39);
        Title("Plánovač   /   12 Pro",764,270,300,13,Color.White);
        buttons[5].SetBounds(764,319,302,44);buttons[5].Text="Médiá a plánovač";
        Title("Rýchle ovládanie",764,413,300,13,Color.White);
        for(int i=0;i<3;i++){int j=i;Add(new[]{"Späť","Domov","Apky"}[j],764+103*i,460,96,()=>{
            var p=phones.FirstOrDefault(z=>z.ready&&list.CheckedItems.Contains(z.id));
            if(p==null){Note("Pripoj vybraný iPhone.");return;}
            Human(p);p.Navigate(j);
        });}
        Title("Ctrl + V    ·    vložiť v okne telefónu",764,531,319,9,Color.Silver);
        Title("Esc    ·    zastaviť úlohu v plánovači",764,561,319,9,Color.Silver);
        foreach(Control c in Controls)if(c.Left>=764)c.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        if(Screen.PrimaryScreen.WorkingArea.Height<735)WindowState=FormWindowState.Maximized;
    }
    MultiBridge(){
        Text="iBridge Studio   /   USB";ClientSize=new Size(435,580);Font=new Font("Segoe UI",10);
        StartPosition=FormStartPosition.Manual;Location=Screen.PrimaryScreen.WorkingArea.Location;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        BackColor=Color.FromArgb(16,17,21);ForeColor=Color.White;
        Controls.AddRange(new Control[]{list,group,password,note,speed,
            new Label{Text="iPhone  /  USB",Left=18,Top=18,Width=200},
            new Label{Text="VNC heslo (voliteľné)",Left=18,Top=231,Width=190}});
        speed.CheckedChanged+=(s,e)=>Note("Zmena sa prejaví po zatvorení a opätovnom otvorení okien.");
        list.Format+=(o,e)=>e.Value="   "+LabelOf((int)e.ListItem);
        list.FormattingEnabled=true;
        list.ItemCheck+=(o,e)=>group.Checked=false;
        group.CheckedChanged+=(o,e)=>{
            foreach(var p in phones)p.Release();
            group.BackColor=group.Checked?Color.DarkRed:BackColor;
            Note(group.Checked?"Spoločné gestá sú zapnuté. Skontroluj rozloženie displejov.":"Každé okno ovláda iba svoj iPhone.");
        };
        Add("Obnoviť",285,10,130,Scan);
        Add("Otvoriť okná",18,269,192,ShowPhones);
        Add("Zavrieť okná",220,269,195,()=>{group.Checked=false;foreach(var p in phones.ToArray())p.Close();});
        filza=Add("Odoslať do Filzy",18,316,192,()=>Import(true));
        upload=Add("Do Fotiek cez aplikáciu",220,316,195,()=>Import(false));
        Add("Médiá a plánovač    /    iPhone 12 Pro",18,520,397,()=>Studio().ShowPanel());
        Dashboard();Shown+=(s,e)=>{Scan();if(benchmark)for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,true);if(list.Items.Count==1||benchmark)ShowPhones();if(muxPort==27015&&!benchmark)Studio();};
        FormClosing+=(s,e)=>{if(studio!=null)studio.Shutdown();foreach(var p in phones.ToArray())p.Close();};
    }
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();
        if(args.Length>0&&args[0]=="--selftest")return SelfTest();
        if(args.Length>0&&(args[0]=="--readcheck"||args[0]=="--photocheck")){
            readcheck=true;Application.ThreadException+=(o,err)=>{Console.WriteLine(err.Exception.ToString());Environment.Exit(1);};
            int result=1;
            var main=new MultiBridge();
            main.Shown+=async (sender,ev)=>{
                try{
                    for(int i=0;i<100&&main.known.Count==0;i++)await Task.Delay(150);
                    var id=main.known.Values.Single(x=>x.Model=="iPhone13,3").Id;
                    int index=main.list.Items.IndexOf(id);main.list.SetItemChecked(index,true);
                    if(!main.phones.Any(x=>x.id==id))main.ShowPhones();
                    for(int i=0;i<80&&!main.phones.Any(p=>p.id==id&&p.ready);i++)await Task.Delay(100);
                    if(args[0]=="--photocheck"){
                        if(args.Length>2&&args[2]=="--home"){var pp=main.phones.Single(x=>x.id==id);pp.Navigate(1);await Task.Delay(1800);pp.Navigate(1);await Task.Delay(1800);}
                        await main.ReadyPhotos(id);
                        if(args.Length>1)await Task.Run(()=>Upload(id,args[1]));
                        Console.WriteLine("OK Photos");result=0;return;
                    }
                    var lines=await main.Studio().VerifyRead();
                    Console.WriteLine("iPhone 12 Pro / USB "+id+" / OCR lines: "+lines);result=0;
                }catch(Exception ex){Console.WriteLine(ex.Message);}finally{main.Close();}
            };
            Application.Run(main);return result;
        }
        if(args.Length>0&&args[0]=="--identify"){foreach(var item in Discover())Console.WriteLine(item.Id+" "+item.Model+" "+item.OS);return 0;}
        if(args.Length>0&&args[0]=="--bench"){
            benchmark=true;
            var main=new MultiBridge();int result=1;
            var poll=new System.Windows.Forms.Timer{Interval=100};
            var clock=Stopwatch.StartNew();
            poll.Tick+=(s,e)=>{
                var phone=main.phones.FirstOrDefault();
                if(phone!=null&&main.phones.All(p=>p.frames>=4)){
                    foreach(var ph in main.phones)Console.WriteLine("OK "+ph.id+" "+ph.w+"x"+ph.h+" received="+ph.received+" frames="+ph.frames+" elapsed="+clock.ElapsedMilliseconds);result=0;main.Close();
                }else if(clock.ElapsedMilliseconds>12000){Console.WriteLine(main.note.Text);main.Close();}
            };
            poll.Start();Application.Run(main);return result;
        }
        if(args.Length>0&&args[0]=="--test"){
            muxPort=int.Parse(args[1]);if(muxPort<49152||muxPort>65535)return 2;
            var app=new MultiBridge();int phase=0,ticks=0,rc=1;
            var t=new System.Windows.Forms.Timer{Interval=120};
            t.Tick+=(o,e)=>{
                if(++ticks>90){Console.WriteLine(app.note.Text);app.Close();return;}
                if(phase==0){
                    if(app.list.Items.Count!=3)return;
                    for(int i=0;i<3;i++)app.list.SetItemChecked(i,true);
                    app.ShowPhones();phase++;return;
                }
                if(phase==1&&app.phones.Count==3&&app.phones.All(p=>p.ready&&p.received>=3&&p.frames>=1)){
                    app.group.Checked=true;
                    var first=app.phones.First();
                    foreach(var p in app.Targets(first))p.TestTap();
                    first.Navigate(1);phase++;return;
                }
                if(phase==2||phase==3){
                    if(app.phones.Any(p=>p.navigating))return;
                    app.phones.First().Navigate(phase==2?2:0);phase++;return;
                }
                if(phase==4){
                    if(app.phones.Any(p=>p.navigating))return;
                    app.group.Checked=false;
                    foreach(var p in app.Targets(app.phones.First()))p.TestTap();
                    Parallel.ForEach(new[]{1,2,3},id=>Upload(id,args[2]));phase++;return;
                }
                if(phase>=5&&++phase>10){rc=0;app.Close();}
            };
            t.Start();Application.Run(app);return rc;
        }
        using(var mutex=new Mutex(false,"Local\\iBridgeStudioPC")){if(!mutex.WaitOne(0)){MessageBox.Show("iBridge Studio už beží.");return 0;}Application.Run(new MultiBridge());}return 0;
    }
}
