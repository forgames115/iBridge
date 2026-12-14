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
class MultiBridge : Form {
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
    static Bitmap Canvas(int w,int h){
        if(w<1||h<1||w*h<1||(long)w*h>16000000)throw new IOException("Rozlíšenie");
        return new Bitmap(w,h,PixelFormat.Format32bppRgb);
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
    class Phone:Form{
        internal int id;
        MultiBridge host;
        PictureBox box=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};
        NetworkStream net;
        TcpClient client;
        volatile bool closed,queued;
        internal volatile bool ready;
        internal int w,h;
        readonly object sync=new object();
        readonly Queue<byte[]> commands=new Queue<byte[]>();
        bool sending;
        List<Phone> held;
        PointF last;
        int mask;
        internal Phone(MultiBridge parent,int number){
            host=parent;id=number;Text="USB "+id+"  •  pripájam";
            ClientSize=new Size(325,Math.Min(620,Screen.PrimaryScreen.WorkingArea.Height-95));
            Controls.Add(box);KeyPreview=true;
            box.MouseDown+=(o,e)=>{
                if(!ready||held!=null||!Position(e.Location,out last))return;
                held=host.Targets(this);mask=e.Button==MouseButtons.Right?4:1;
                box.Capture=true;Broadcast(mask);
            };
            box.MouseMove+=(o,e)=>{PointF p;if(held!=null&&Position(e.Location,out p)){last=p;Broadcast(mask);}};
            box.MouseUp+=(o,e)=>Release();
            box.MouseCaptureChanged+=(o,e)=>{if(!box.Capture)Release();};
            Deactivate+=(o,e)=>Release();
            box.MouseWheel+=(o,e)=>{PointF p;if(ready&&held==null&&Position(e.Location,out p))
                foreach(var d in host.Targets(this)){d.Send(Pointer(e.Delta>0?8:16,p,d.w,d.h));d.Send(Pointer(0,p,d.w,d.h));}};
            box.MouseEnter+=(o,e)=>{if(ContainsFocus)box.Focus();};
            KeyPress+=(o,e)=>{
                int key=e.KeyChar;
                if(key==13)key=0xff0d;else if(key==8)key=0xff08;else if(key<32)return;
                else if(key>255)key|=0x1000000;
                foreach(var d in host.Targets(this))foreach(byte down in new byte[]{1,0})
                    d.Send(new byte[]{4,down,0,0,Lo(key>>24),Lo(key>>16),Hi(key),Lo(key)});
                e.Handled=true;
            };
            FormClosing+=(o,e)=>{Release();closed=true;ready=false;if(client!=null)client.Close();if(box.Image!=null)box.Image.Dispose();};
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
                bmp=Canvas(w,h);Request(false);client.ReceiveTimeout=0;
                while(!closed){
                    int kind=Take(1)[0];
                    if(kind==2)continue;
                    if(kind==3){Take(3);Take(Number());continue;}
                    if(kind!=0)throw new IOException("RFB správa "+kind);
                    int count=U(Take(3),1);bool resize=false;
                    while(count-->0){
                        var r=Take(8);int x=U(r,0),y=U(r,2),a=U(r,4),b=U(r,6),enc=Number();
                        if(enc==-223){ready=false;bmp.Dispose();w=a;h=b;bmp=Canvas(w,h);resize=true;continue;}
                        if(enc!=0||x+a>w||y+b>h||a*b==0)throw new IOException("RFB obdĺžnik");
                        var area=bmp.LockBits(new Rectangle(x,y,a,b),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
                        try{
                            var line=new byte[a*4];
                            for(int row=0;row<b;row++){
                                for(int i=0;i<line.Length;){int n=net.Read(line,i,line.Length-i);if(n==0)throw new EndOfStreamException();i+=n;}
                                Marshal.Copy(line,0,IntPtr.Add(area.Scan0,row*area.Stride),line.Length);
                            }
                        }finally{bmp.UnlockBits(area);}
                    }
                    if(!resize&&!closed){
                        while(queued&&!closed)Thread.Sleep(3);
                        if(closed)break;
                        int sw=Math.Min(w,800);var img=new Bitmap(bmp,sw,Math.Max(1,h*sw/w));queued=true;
                        BeginInvoke((Action)(()=>{
                            if(closed){img.Dispose();return;}
                            var old=box.Image;box.Image=img;if(old!=null)old.Dispose();
                            if(!ready){ready=true;Text="iBridge   /   USB "+id+"   •   "+w+" × "+h;box.Focus();}
                            queued=false;
                        }));
                    }
                    Request(!resize);
                }
                return "Odpojené";
            }catch(Exception e){return e.Message;}
            finally{ready=false;secret=null;if(bmp!=null)bmp.Dispose();if(client!=null)client.Close();}
        }
        internal void TestTap(){var point=new PointF(.25f,.75f);Send(Pointer(1,point,w,h));Send(Pointer(0,point,w,h));}
        internal string secret;
    }

    List<Phone> phones=new List<Phone>();
    CheckedListBox list=new CheckedListBox{CheckOnClick=true,Left=18,Top=56,Width=400,Height=118,BorderStyle=BorderStyle.None,BackColor=Color.FromArgb(34,48,69),ForeColor=Color.White};
    CheckBox group=new CheckBox{Left=18,Top=182,Width=396,Height=33,Text="Spoločné ovládanie označených telefónov",Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat};
    TextBox password=new TextBox{UseSystemPasswordChar=true,Left=215,Top=228,Width=200,MaxLength=8};
    Label note=new Label{Left=18,Top=365,Width=400,Height=110};
    Button upload;
    void Note(string message){note.Text=message;}
    List<Phone> Targets(Phone source){
        var ids=list.CheckedItems.Cast<int>().ToArray();
        if(!group.Checked||!ids.Contains(source.id))return new List<Phone>{source};
        return phones.Where(p=>p.ready&&ids.Contains(p.id)).ToList();
    }
    Button Add(string text,int x,int y,int width,Action run){
        Button b=new Button{Text=text,Left=x,Top=y,Width=width,Height=37,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(42,72,105)};
        b.FlatAppearance.BorderSize=0;b.Click+=(o,e)=>run();Controls.Add(b);return b;
    }
    void Scan(){
        group.Checked=false;
        try{
            int[] ids=Devices();
            foreach(var p in phones.ToArray())if(!ids.Contains(p.id))p.Close();
            list.Items.Clear();foreach(int id in ids)list.Items.Add(id,ids.Length==1);
            Note(ids.Length==0?"Pripoj iPhone dátovým káblom.":"Označ zariadenia a otvor okná. Na import otvor na každom iPhone aplikáciu iBridge Photos.");
        }catch(Exception e){Note(e.Message);}
    }
    void ShowPhones(){
        var ids=list.CheckedItems.Cast<int>().ToArray();
        if(ids.Length==0){Note("Označ aspoň jeden iPhone.");return;}
        var rect=Screen.FromControl(this).WorkingArea;
        int cw=Math.Min(375,Math.Max(200,(rect.Width-450)/ids.Length));
        int i=0;
        foreach(int id in ids){
            var old=phones.FirstOrDefault(item=>item.id==id);
            if(old!=null&&old.ready){old.WindowState=FormWindowState.Normal;old.Activate();i++;continue;}
            if(old!=null)old.Close();
            var p=new Phone(this,id){secret=password.Text,StartPosition=FormStartPosition.Manual};
            p.SetBounds(rect.Left+445+i*cw,rect.Top,cw,Math.Min(rect.Height,cw*2+32));
            p.FormClosed+=(s,e)=>phones.Remove(p);phones.Add(p);p.Show(this);i++;
        }
        password.Clear();
    }
    async void Import(){
        var ids=list.CheckedItems.Cast<int>().ToArray();
        if(ids.Length==0){Note("Označ cieľové telefóny.");return;}
        using(var pick=new OpenFileDialog{Multiselect=true,Title="Odoslať do Fotiek • USB "+String.Join(", ",ids),Filter="Fotky a videá|*.jpg;*.jpeg;*.png;*.heic;*.mov;*.mp4;*.m4v"}){
            if(pick.ShowDialog()!=DialogResult.OK)return;
            var files=pick.FileNames;
            upload.Enabled=false;Note("Prenášam do Fotiek…");
            try{
                var results=await Task.WhenAll(ids.Select(id=>Task.Run(()=>{
                    int n=0;
                    try{foreach(string file in files){Upload(id,file);n++;}return "USB "+id+": uložených "+n;}
                    catch(Exception ex){return "USB "+id+" ("+n+"/"+files.Length+"): "+ex.Message;}
                })));
                Note(String.Join(Environment.NewLine,results));
            }finally{upload.Enabled=true;}
        }
    }
    MultiBridge(){
        Text="iBridge   /   Multi USB";ClientSize=new Size(435,480);Font=new Font("Segoe UI",10);
        StartPosition=FormStartPosition.Manual;Location=Screen.PrimaryScreen.WorkingArea.Location;
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        BackColor=Color.FromArgb(15,26,42);ForeColor=Color.White;
        Controls.AddRange(new Control[]{list,group,password,note,
            new Label{Text="iPhone  /  USB",Left=18,Top=18,Width=200},
            new Label{Text="VNC heslo (voliteľné)",Left=18,Top=231,Width=190}});
        list.Format+=(o,e)=>e.Value="   iPhone   •   USB "+e.ListItem;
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
        upload=Add("Odoslať fotky a videá do označených iPhonov",18,316,397,Import);
        Shown+=(s,e)=>{Scan();if(list.Items.Count==1)ShowPhones();};
    }
    [STAThread] static int Main(string[] args){
        Application.EnableVisualStyles();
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
                if(phase==1&&app.phones.Count==3&&app.phones.All(p=>p.ready)){
                    app.group.Checked=true;
                    var first=app.phones.First();
                    foreach(var p in app.Targets(first))p.TestTap();
                    app.group.Checked=false;
                    foreach(var p in app.Targets(first))p.TestTap();
                    Parallel.ForEach(new[]{1,2,3},id=>Upload(id,args[2]));phase++;return;
                }
                if(phase>=2&&++phase>6){rc=0;app.Close();}
            };
            t.Start();Application.Run(app);return rc;
        }
        Application.Run(new MultiBridge());return 0;
    }
}
