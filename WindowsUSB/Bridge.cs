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

class Bridge : Form {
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
    static int Device(){
        using(var c=new TcpClient()){
            var devs=Mux(c,"<string>ListDevices</string>").Descendants("dict")
                .Where(x=>Value(x,"ConnectionType")=="USB").ToArray();
            if(devs.Length!=1) throw new IOException("Pripoj práve jeden iPhone cez USB.");
            return int.Parse(Value(devs[0],"DeviceID"));
        }
    }
    static TcpClient Open(int id,int port){
        var c=new TcpClient();
        try {
            var r=Mux(c,"<string>Connect</string><key>DeviceID</key><integer>"+id+"</integer><key>PortNumber</key><integer>"+(ushort)IPAddress.HostToNetworkOrder((short)port)+"</integer>");
            if(Value(r.Element("dict"),"Number")!="0") throw new IOException("Port "+port+" je zatvorený.");
            return c;
        } catch { c.Close(); throw; }
    }
    static string Line(Stream s){
        var b=new StringBuilder();
        while(b.Length<8192){int v=s.ReadByte(); if(v<0) throw new EndOfStreamException(); if(v==10) return b.ToString().Trim(); b.Append((char)v);}
        throw new IOException();
    }
    static dynamic Api(int id,string path,object body=null){
        using(var c=Open(id,8100)){
            var s=c.GetStream();
            var json=new JavaScriptSerializer {MaxJsonLength=32000000};
            var b=body==null?new byte[0]:Encoding.UTF8.GetBytes(json.Serialize(body));
            var h=Encoding.ASCII.GetBytes((body==null?"GET ":"POST ")+path+" HTTP/1.1\r\nHost: localhost:8100\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: "+b.Length+"\r\n\r\n");
            s.Write(h,0,h.Length); s.Write(b,0,b.Length);
            var status=Line(s); int len=-1; string line; bool chunk=false;
            while((line=Line(s))!=""){
                if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)) len=int.Parse(line.Substring(15));
                if(line.ToLowerInvariant().Contains("transfer-encoding: chunked")) chunk=true;
            }
            if(!status.StartsWith("HTTP/1.")||!status.Contains(" 200 ")) throw new IOException("WDA "+status);
            using(var buf=new MemoryStream()){
                if(chunk){
                    for(;;){int n=Convert.ToInt32(Line(s).Split(';')[0],16); if(n==0) break;
                        if(buf.Length+n>32000000) throw new IOException();
                        buf.Write(Read(s,n),0,n); Line(s);}
                } else buf.Write(Read(s,len),0,len);
                var result=json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(buf.ToArray()));
                var val=result["value"] as Dictionary<string,object>;
                if(val!=null&&val.ContainsKey("error")) throw new IOException("WDA: "+val["error"]);
                return result;
            }
        }
    }
    static Bitmap Frame(int id){
        byte[] bytes=Convert.FromBase64String((string)Api(id,"/screenshot")["value"]);
        using(var ms=new MemoryStream(bytes))
        using(var img=Image.FromStream(ms)) return new Bitmap(img);
    }
    static Point Map(Point p,Size box,Size phone){
        double k=Math.Min((double)box.Width/phone.Width,(double)box.Height/phone.Height);
        return new Point((int)Math.Floor((p.X-(box.Width-phone.Width*k)/2)/k),(int)Math.Floor((p.Y-(box.Height-phone.Height*k)/2)/k));
    }
    static string Session(int id){
        dynamic r=Api(id,"/session",new {capabilities=new {alwaysMatch=new Dictionary<string,string>(),firstMatch=new object[]{new {}}}});
        string sid=r.ContainsKey("sessionId")?r["sessionId"]:r["value"]["sessionId"];
        if(String.IsNullOrEmpty(sid)) throw new IOException("WDA session");
        return "/session/"+sid;
    }
    static Size ScreenSize(int id,string path){
        dynamic a=Api(id,path+"/window/size")["value"];
        return new Size(Convert.ToInt32(a["width"]),Convert.ToInt32(a["height"]));
    }
    static void Touch(int id,string path,Point a,Point b,double sec){
        if(Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y)>6)
            Api(id,path+"/wda/dragfromtoforduration",new {fromX=a.X,fromY=a.Y,toX=b.X,toY=b.Y,duration=0.1});
        else if(sec>0.45) Api(id,path+"/wda/touchAndHold",new {x=a.X,y=a.Y,duration=Math.Min(sec,5)});
        else Api(id,path+"/wda/tap",new {x=a.X,y=a.Y});
    }
    static void Home(int id){Api(id,"/wda/homescreen",new {});}
    static void TypeText(int id,string path,string text){Api(id,path+"/wda/keys",new {value=new[]{text}});}
    static async Task Viewer(TcpClient phone, CancellationToken token){
        using(phone){
            var l=new TcpListener(IPAddress.Loopback,0);
            l.Start(1);
            try {
                var file=Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432")??Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"TightVNC","tvnviewer.exe");
                Process.Start(file,"127.0.0.1::"+((IPEndPoint)l.LocalEndpoint).Port);
                var accept=l.AcceptTcpClientAsync();
                if(await Task.WhenAny(accept,Task.Delay(20000,token))!=accept) throw new IOException("Viewer timeout");
                using(var pc=await accept){
                    l.Stop(); phone.ReceiveTimeout=0;
                    var a=phone.GetStream(); var b=pc.GetStream();
                    await Task.WhenAny(a.CopyToAsync(b),b.CopyToAsync(a),Task.Delay(-1,token));
                }
            } finally {l.Stop();}
        }
    }
    PictureBox view=new PictureBox{Dock=DockStyle.Fill,BackColor=Color.FromArgb(12,16,24),SizeMode=PictureBoxSizeMode.Zoom};
    Label info=new Label{Dock=DockStyle.Bottom,Height=55,TextAlign=ContentAlignment.MiddleCenter};
    FlowLayoutPanel bar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=48,Padding=new Padding(5)};
    CancellationTokenSource stop=new CancellationTokenSource();
    Process runner;
    Size phoneSize;
    Point start; Stopwatch watch;
    int device; string session;
    SemaphoreSlim gate=new SemaphoreSlim(1);
    void ButtonFor(string title,Action click){
        var btn=new Button{Text=title,FlatStyle=FlatStyle.Flat,AutoSize=true,Height=32,BackColor=Color.FromArgb(36,58,80)};
        btn.FlatAppearance.BorderSize=0; btn.Click+=(s,e)=>{view.Focus(); click();};bar.Controls.Add(btn);
    }
    async void Send(Action<int,string> fn){
        var path=session; int id=device;
        if(path==null) return;
        await gate.WaitAsync();
        try {if(session==path && device==id)await Task.Run(()=>fn(id,path));}
        catch(Exception ex){info.Text=ex.Message;}
        finally {gate.Release();}
    }
    Bridge(){
        Text="iBridge  /  USB";BackColor=Color.FromArgb(22,31,44);ForeColor=Color.White;
        Font=new Font("Segoe UI",10);MinimumSize=new Size(440,440);ClientSize=new Size(464,Math.Min(840,Screen.PrimaryScreen.WorkingArea.Height-60));
        Controls.Add(view);Controls.Add(info);Controls.Add(bar);
        ButtonFor("Pripojiť",()=>Connect(false));
        ButtonFor("Spustiť WDA",()=>Connect(true));
        ButtonFor("Domov",()=>Send((i,p)=>Home(i)));
        ButtonFor("Odpojiť",()=>Disconnect());
        view.MouseDown+=(s,e)=>{view.Focus();watch=null;if(session==null)return;
            if(e.Button==MouseButtons.Right){Send((i,p)=>Home(i));return;}
            start=Map(e.Location,view.ClientSize,phoneSize);
            if(new Rectangle(Point.Empty,phoneSize).Contains(start))watch=Stopwatch.StartNew();};
        view.MouseUp+=(s,e)=>{if(watch==null||session==null)return;
            double t=watch.Elapsed.TotalSeconds;watch=null;
            var a=start;var b=Map(e.Location,view.ClientSize,phoneSize);
            if(new Rectangle(Point.Empty,phoneSize).Contains(b))Send((i,p)=>Touch(i,p,a,b,t));};
        view.MouseWheel+=(s,e)=>{var a=new Point(phoneSize.Width/2,phoneSize.Height/2);var b=new Point(a.X,a.Y+Math.Sign(e.Delta)*phoneSize.Height/4);Send((i,p)=>Touch(i,p,a,b,.1));};
        KeyPreview=true;
        KeyPress+=(s,e)=>{if(session!=null && (!char.IsControl(e.KeyChar)||e.KeyChar=='\r'||e.KeyChar=='\b')){
            e.Handled=true;var str=e.KeyChar=='\r'?"\n":e.KeyChar.ToString();Send((i,p)=>TypeText(i,p,str));}};
        Shown+=(s,e)=>Connect(false);FormClosing+=(s,e)=>Disconnect();
    }
    void Disconnect(){
        stop.Cancel();session=null;watch=null;
        if(runner!=null){try{if(!runner.HasExited)runner.Kill();}catch{} runner.Dispose();runner=null;}
        var old=view.Image; view.Image=null;if(old!=null)old.Dispose();info.Text="Odpojené";
    }
    static Process Python(string args){
        return Process.Start(new ProcessStartInfo("python.exe","-m pymobiledevice3 "+args){UseShellExecute=false,CreateNoWindow=true});
    }
    bool busy;
    async void Connect(bool launch){
        if(busy)return;
        busy=true;
        if(session!=null){busy=false;return;}
        stop=new CancellationTokenSource();var token=stop.Token;
        try{
            info.Text="Hľadám iPhone cez USB…";
            int id=await Task.Run(()=>Device());device=id;
            if(!launch){
                TcpClient v=null;
                try{v=await Task.Run(()=>Open(id,5901));}catch(IOException){}
                if(v!=null){info.Text="TrollVNC  •  USB  /  ovládanie v TightVNC";await Viewer(v,token);info.Text="Odpojené";return;}
            }
            token.ThrowIfCancellationRequested();
            bool ready=true;
            try{await Task.Run(()=>{Api(id,"/status");});}
            catch(IOException){ready=false;}
            if(!ready){
                if(!launch)throw new IOException("USB pripojené. Zapni TrollVNC alebo klikni na Spustiť WDA.");
                info.Text="Pripájam vývojársky obraz iOS…";
                using(var proc=Python("mounter auto-mount")){
                    using(token.Register(()=>{try{proc.Kill();}catch{}})) await Task.Run(()=>proc.WaitForExit());
                    if(proc.ExitCode!=0)throw new IOException("Obraz iOS sa nepodarilo pripojiť. Skontroluj internet a Developer Mode.");
                }
                token.ThrowIfCancellationRequested();
                if(runner==null||runner.HasExited) runner=Python("developer dvt xcuitest com.facebook.WebDriverAgentRunner.xctrunner");
                info.Text="Spúšťam WebDriverAgent…";
                for(int n=0;n<45;n++){
                    await Task.Delay(1000,token);
                    try{await Task.Run(()=>{Api(id,"/status");});break;}catch(IOException){}
                    if(runner.HasExited||n==44)throw new IOException("WDA sa nespustil. Over podpis aplikácie a odomkni iPhone.");
                }
            }
            string path=await Task.Run(()=>Session(id));
            phoneSize=await Task.Run(()=>ScreenSize(id,path));
            token.ThrowIfCancellationRequested();
            info.Text="USB  •  Klikni, ťahaj alebo píš. Pravé tlačidlo = Domov";
            while(!token.IsCancellationRequested){
                var img=await Task.Run(()=>Frame(id));
                if(token.IsCancellationRequested){img.Dispose();break;}
                if((img.Width>img.Height)!=(phoneSize.Width>phoneSize.Height))phoneSize=await Task.Run(()=>ScreenSize(id,path));
                var old=view.Image;view.Image=img;if(old!=null)old.Dispose();session=path;
                await Task.Delay(35,token);
            }
        } catch(Exception ex){if(!token.IsCancellationRequested) info.Text=ex.Message;}
        finally{session=null;busy=false;}
    }
    [STAThread] static int Main(string[] args){
        if(args.Length>0){
            try{
                if(args[0]=="--mock"){muxPort=int.Parse(args[1]);if(muxPort<49152)return 4;}
                int id=Device();Console.WriteLine("USB OK");
                foreach(int port in new[]{5901,8100})try{using(Open(id,port))Console.WriteLine(port+" open");}catch(IOException){Console.WriteLine(port+" closed");}
                if(args[0]=="--mock"){
                    if(Map(new Point(200,300),new Size(400,600),new Size(300,600))!=new Point(150,300))return 2;
                    var p=Session(id);var sz=ScreenSize(id,p);
                    using(var img=Frame(id))if(img.Size!=sz)return 3;
                    Touch(id,p,new Point(5,6),new Point(5,6),.1);
                    Touch(id,p,new Point(5,6),new Point(5,6),1);
                    Touch(id,p,new Point(5,6),new Point(5,30),.1);
                    TypeText(id,p,"č");Home(id);
                }
                return 0;
            }catch(Exception e){Console.WriteLine(e);return 1;}
        }
        Application.EnableVisualStyles();Application.Run(new Bridge());return 0;
    }
}