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
            Controls.Add(box);AddNavigation();KeyPreview=true;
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
                    Request(!resize);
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


}