using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
partial class MultiBridge {
    Phone phone;
    string identity;
    Panel view=new Panel{BackColor=Color.Black};
    Label info,session,device,amount;
    TextBox filter=new TextBox(),pwd=new TextBox{UseSystemPasswordChar=true,MaxLength=8};
    ListBox names=new ListBox();
    List<string> catalog=new List<string>();
    string current="";
    Button run,refresh,connect;
    CancellationTokenSource stop;
    static readonly Color mint=Color.FromArgb(95,234,189),field=Color.FromArgb(31,35,43);
    string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"iBridge12");
    string cache {get{return Path.Combine(folder,"containers.txt");}}
    string LabelOf(int id){return "iPhone 12 Pro   /   USB "+id;}
    void UpdateNames(){device.Text=LabelOf(phone.id)+"   ·   "+phone.w+" × "+phone.h;}
    List<Phone> Targets(Phone p){return new List<Phone>{p};}
    void Human(Phone p){if(!manual)Cancel();}
    void Cancel(){if(stop!=null)stop.Cancel();}
    void Note(string message){if(!IsDisposed)info.Text=message;}
    T Put<T>(T c,int x,int y,int w,int h) where T:Control{c.SetBounds(x,y,w,h);Controls.Add(c);return c;}
    Label L(string s,int x,int y,int w,int h,float sz,Color c){return Put(new Label{Text=s,Font=new Font("Segoe UI Semibold",sz),ForeColor=c},x,y,w,h);}
    Button B(string s,int x,int y,int w,Color color,Action action){
        var b=Put(new Button{Text=s,FlatStyle=FlatStyle.Flat,BackColor=color,Cursor=Cursors.Hand},x,y,w,39);
        b.FlatAppearance.BorderSize=0;b.Click+=(o,e)=>action();return b;
    }
    MultiBridge(){
        Font=new Font("Segoe UI",10);Text="iBridge Chain   /   12 Pro";BackColor=Color.FromArgb(15,17,22);ForeColor=Color.White;
        ClientSize=new Size(Math.Min(1240,Screen.PrimaryScreen.WorkingArea.Width-24),660);StartPosition=FormStartPosition.CenterScreen;
        AutoScroll=true;AutoScrollMinSize=new Size(1230,651);
        if(Screen.PrimaryScreen.WorkingArea.Height<700)Height=Screen.PrimaryScreen.WorkingArea.Height;
        L("iBridge 12",24,15,230,38,19,Color.White);
        device=L("Pripájam iPhone 12 Pro…",24,62,436,25,10,mint);
        L("DORITOS LEGACY",24,107,208,23,9,Color.Silver);
        amount=L("",246,107,206,23,9,Color.Silver);
        session=L("Aktívny  ·  neoverený",24,132,425,36,14,mint);
        L("Hľadať",24,182,75,24,10,Color.Silver);
        Put(filter,102,178,343,29);filter.TextChanged+=(s,e)=>Render();
        Put(names,24,217,421,196);names.IntegralHeight=false;names.BorderStyle=BorderStyle.None;names.Font=new Font("Segoe UI",11);
        foreach(Control c in new Control[]{filter,pwd,names}){c.BackColor=field;c.ForeColor=Color.White;}
        refresh=B("Načítať z Doritos",24,422,177,field,()=>Start(Sync));
        run=B("Prepnúť a otvoriť Instagram",211,422,234,Color.FromArgb(10,109,84),()=>{string s=names.SelectedItem as string;if(s!=null)Start(()=>Switch(s));else Note("Vyber kontajner.");});
        B("Zastaviť  ·  Esc",24,470,177,Color.FromArgb(108,43,53),Cancel);
        connect=B("Obnoviť spojenie",211,470,234,field,()=>Start(Connect));
        info=L("Vyber kontajner alebo načítaj aktuálny zoznam.",24,526,425,71,10,Color.Gainsboro);
        L("Heslo VNC  ·  voliteľné",24,610,204,25,9,Color.Gray);Put(pwd,238,607,207,28);
        Put(view,470,14,380,626);KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)Cancel();};
        BuildPlans();
        Shown+=(s,e)=>{LoadPlans();Start(Connect);};
        FormClosing+=(s,e)=>{clock.Stop();Cancel();if(phone!=null)phone.Close();};
    }
    void Render(){
        var old=names.SelectedItem as string;names.BeginUpdate();names.Items.Clear();
        foreach(string s in catalog)if(s.IndexOf(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)names.Items.Add(s);
        if(old!=null&&names.Items.Contains(old))names.SelectedItem=old;names.EndUpdate();
        amount.Text="V zozname   "+names.Items.Count+" / "+catalog.Count;
        session.Text="Aktívny  ·  "+(current==""?"neoverený":current);
    }
    async void Start(Func<Task> work){
        if(stop!=null){Note("Prebieha postup. Zastavíš ho cez Esc.");return;}
        stop=new CancellationTokenSource();run.Enabled=connect.Enabled=refresh.Enabled=false;
        try{await work();}
        catch(OperationCanceledException){Note("Zastavené. Pred ďalším krokom skontroluj telefón.");}
        catch(Exception e){Note(e.Message);if(executing)progress.Text="Zastavené • "+e.Message;}
        finally{if(phone!=null)phone.highDetail=false;stop.Dispose();stop=null;if(!IsDisposed)run.Enabled=connect.Enabled=refresh.Enabled=true;}
    }
    async Task Connect(){
        Note("Overujem model cez USB…");
        if(phone!=null){phone.Close();phone=null;}
        current="";device.Text="Hľadám 12 Pro…";
        Directory.CreateDirectory(folder);
        var pin=Path.Combine(folder,"device.txt");
        identity=File.Exists(pin)?File.ReadAllText(pin):"";
        var devices=await Task.Run(()=>Discover());stop.Token.ThrowIfCancellationRequested();
        var d=devices.SingleOrDefault(x=>x.Model=="iPhone13,3"&&(identity==""||identity==x.Identity));
        if(d==null||String.IsNullOrEmpty(d.Identity))throw new IOException("Pripoj pôvodný iPhone 12 Pro a obnov spojenie.");
        identity=d.Identity;File.WriteAllText(pin,identity);
        catalog=File.Exists(cache)?File.ReadAllLines(cache).Where(x=>x.Length>0).Distinct().Take(200).ToList():new List<string>();Render();
        phone=new Phone(this,d.Id){TopLevel=false,FormBorderStyle=FormBorderStyle.None,Dock=DockStyle.Fill,fast=true,secret=pwd.Text};
        pwd.Clear();view.Controls.Add(phone);phone.Show();
        for(int i=0;i<100&&!phone.ready;i++)await Task.Delay(100,stop.Token);
        Check();Note("Pripojené. Načítaj kontajnery z Doritos alebo vyber uložený názov.");
    }
    void Check(){
        stop.Token.ThrowIfCancellationRequested();
        if(phone==null||!phone.ready||phone.w>=phone.h)throw new IOException("Skontroluj TrollVNC, odomknutie a orientáciu. Obnov spojenie.");
    }
    async Task Delay(int n){await Task.Delay(n,stop.Token);Check();}
    async Task Identity(){
        Check();var id=phone.id;
        var all=await Task.Run(()=>Discover());Check();
        if(!all.Any(d=>d.Id==id&&d.Model=="iPhone13,3"&&d.Identity==identity))throw new IOException("Zmena USB. Obnov spojenie.");
        phone.highDetail=true;
    }
    async Task Tap(float x,float y,int button=1){
        Check();phone.Touch(button,x,y);
        try{await Delay(82);}finally{if(phone.ready)phone.Touch(0,x,y);}
        await Delay(810);
    }
    async Task Drag(float x,float y,float endX,float endY){
        Check();phone.Touch(1,x,y);
        try{for(int i=1;i<=19;i++){float u=i/19f;u=u*u*(3-2*u);await Delay(18);phone.Touch(1,x+(endX-x)*u,y+(endY-y)*u);}await Delay(180);}
        finally{if(phone.ready)phone.Touch(0,endX,endY);}
        await Delay(780);
    }
    class Hit{public string s;public float x,y;public bool card;}
    static string Norm(string s){return Regex.Replace(s.ToLowerInvariant(),@"[^\p{L}\d]","");}
    class Page{
        public List<Hit> lines=new List<Hit>();
        public string all,dialog="";
        public bool Has(string s){return all.Contains(Norm(s));}
        public bool Doritos{get{return Has("Containers")&&(Has("Proxy")||Has("Location")||Has("Export")||Has("Ungrouped"));}}
        public bool Top{get{return Doritos&&Has("Export")&&Has("Import")&&lines.Any(l=>l.s=="export"&&l.y>.38f);}}
        public IEnumerable<Hit> Cards{get{return lines.Where(h=>h.card&&h.y>.07f&&h.y<.89f);}}
        public string Active(){
            if(!Top)return "";
            var exp=lines.FirstOrDefault(l=>l.s.IndexOf("Export",StringComparison.OrdinalIgnoreCase)>=0);
            if(exp==null)return "";
            var item=Cards.OrderByDescending(h=>h.y).FirstOrDefault(h=>h.y<exp.y&&h.y>exp.y-.18f);
            return item==null?"":item.s;
        }
    }
    static Page Parse(Bitmap b){
        var r=Reader.Scan(b);var p=new Page{all=Norm(r.Text)};
        foreach(var line in r.Lines){
            var words=line.Words;if(words.Count==0)continue;
            var a=words.First().BoundingRect;var z=words.Last().BoundingRect;
            string label=line.Text.Trim();
            float yy=(float)((a.Y+a.Height*.5)/b.Height);
            bool card=false;
            if(a.X/b.Width>.05&&a.X/b.Width<.11&&yy>.06&&yy<.90){
                int vivid=0;
                for(float dx=.085f;dx<.13f;dx+=.005f)
                    for(float dy=.037f;dy<.058f;dy+=.002f){
                        Color px=b.GetPixel((int)(dx*b.Width),(int)((yy+dy)*b.Height));
                        if(px.R>155&&px.R>px.G+45)vivid++;
                    }
                label=Regex.Replace(label,@"\s+(?:Empty|\d+(?:[.,]\d+)?\s*[KMG]B)\b.*$","",RegexOptions.IgnoreCase).Trim();
                var m=Regex.Match(label,@"^Container\s+(\d+[\p{L}\d._-]*)(?=\s|$)",RegexOptions.IgnoreCase);
                if(m.Success&&Regex.IsMatch(label,@"^Container\s+\S+$"))label="Container "+m.Groups[1].Value;
                card=(vivid>=5||m.Success)&&label.Length>0&&!label.StartsWith("iPhone",StringComparison.OrdinalIgnoreCase);
            }
            p.lines.Add(new Hit{s=label,card=card,x=card?.21f:(float)((a.X+z.X+z.Width)*.5/b.Width),y=yy});
            foreach(var word in words){
                string key=Norm(word.Text);
                if(key!="instagram"&&key!="doritos"&&key!="switch"&&key!="export")continue;
                var w=word.BoundingRect;
                p.lines.Add(new Hit{s=key,x=(float)((w.X+w.Width/2)/b.Width),y=(float)((w.Y+w.Height/2)/b.Height)});
            }
        }
        return p;
    }
    async Task<Page> ReadPage(bool dialog=false){
        Check();int frame=phone.frames;phone.RefreshScreen();
        for(int i=0;i<42&&phone.frames==frame;i++)await Delay(80);
        if(frame==phone.frames)throw new IOException("Obraz sa neobnovil.");
        using(var b=phone.Snapshot()){
            var page=await Task.Run(()=>{
                var p=Parse(b);
                if(dialog){
                    var box=new Rectangle((int)(b.Width*.16),(int)(b.Height*.37),(int)(b.Width*.68),(int)(b.Height*.27));
                    using(var crop=b.Clone(box,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
                        var r=Reader.Scan(crop);
                        p.dialog=r.Text;
                        foreach(var w in r.Lines.SelectMany(l=>l.Words).Where(w=>Norm(w.Text)=="switch")){
                            var q=w.BoundingRect;
                            p.lines.Add(new Hit{s="switch",x=(float)((box.X+q.X+q.Width/2)/b.Width),y=(float)((box.Y+q.Y+q.Height/2)/b.Height)});
                        }
                    }
                }
                return p;
            });Check();return page;
        }
    }
    async Task Open(string label){
        var page=await ReadPage();
        if(!page.Has("Filza")&&(!page.Has("Search")||page.Doritos||!page.Has("Safari"))){await Tap(.5f,.5f,4);await Delay(620);page=await ReadPage();}
        for(int i=0;i<4;i++){
            if(!page.Has("Search")&&!page.Has("Hľadať")&&!page.Has("Filza"))break;
            var hit=page.lines.FirstOrDefault(l=>l.s==label&&l.x>.75f&&Math.Abs(l.y-(label=="doritos"?.525f:.294f))<.035f);
            if(hit!=null&&page.Has("Filza")&&(page.Has("Legacy")||page.Has("Dopamine"))){await Tap(.844f,hit.y-.05f);await Delay(650);return;}
            if(i<3){await Drag(.81f,.58f,.18f,.58f);page=await ReadPage();}
        }
        throw new IOException("Nenašiel som "+label+". Otvor aplikáciu ručne na 12 Pro.");
    }
    async Task<Page> ReadTop(){
        await Identity();Note("Kontrolujem obraz Doritos Legacy…");
        var p=await ReadPage();
        if(p.Has("Switch Container")&&p.Has("Cancel"))throw new IOException("Otvorený dialóg. Zvoľ Cancel a spusti výber znova.");
        if(!p.Doritos){await Open("doritos");p=await ReadPage();if(!p.Doritos){await Delay(850);p=await ReadPage();}}
        if(!p.Top&&p.Has("Proxy")&&p.Has("Containers")&&!p.Cards.Any()){await Tap(.298f,.93f);p=await ReadPage();}
        if(!p.Doritos||p.Has("Switch Container"))throw new IOException("Otvor kartu Containers v Doritos Legacy.");
        if(!p.Top){await Tap(.50f,.027f);await Delay(650);p=await ReadPage();}
        for(int i=0;i<6&&p.Doritos&&!p.Top;i++){await Drag(.42f,.22f,.42f,.83f);p=await ReadPage();}
        if(!p.Top)throw new IOException("Prejdi hore na Current Session a zopakuj krok.");
        current=p.Active();Render();return p;
    }
    async Task<Hit> Search(string wanted){
        var page=await ReadTop();var seen=new List<string>();string prev=null;
        for(int n=0;n<12;n++){
            if(!page.Doritos)throw new IOException("Zoznam už nie je viditeľný.");
            var rows=page.Cards.Where(x=>!page.Top||x.y>.59f).OrderBy(x=>x.y).ToList();
            foreach(var row in rows)if(!seen.Contains(row.s))seen.Add(row.s);
            if(wanted!=null){
                if(current==wanted)return null;
                var match=rows.SingleOrDefault(x=>x.s==wanted);
                if(match!=null&&match.y>.12f&&match.y<.83f){
                    await Delay(250);var check=await ReadPage();
                    var stable=check.Cards.Where(h=>h.s==wanted&&Math.Abs(h.y-match.y)<.022f).ToArray();
                    if(check.Doritos&&stable.Length==1)return stable[0];
                    page=check;continue;
                }
                if(match!=null){await Drag(.42f,.52f,.42f,match.y>.8f?.30f:.74f);page=await ReadPage();continue;}
            }
            var key=String.Join("|",rows.Select(x=>x.s));
            if(key==prev&&n>1)break;prev=key;
            Note("Načítavam Doritos   ·   "+seen.Count+" názvov");
            await Drag(.41f,.78f,.41f,.36f);page=await ReadPage();
        }
        if(wanted!=null)throw new IOException("Názov sa nezhoduje. Obnov zoznam.");
        if(seen.Count==0)throw new IOException("Nepodarilo sa prečítať karty.");
        catalog=seen;File.WriteAllLines(cache,catalog);filter.Clear();Render();
        Note("Načítané názvy: "+catalog.Count+". Pri chýbajúcej položke zopakuj načítanie.");
        return null;
    }
    async Task Sync(){await Search(null);}
    static bool Confirm(Page p,string wanted){
        var s=Norm(p.dialog);
        if(String.IsNullOrWhiteSpace(wanted)||!s.Contains("switchcontainer")||!s.Contains("cancel")||!s.Contains("appsinstagramalllisted"))return false;
        var m=Regex.Match(p.dialog,@"Switch\s+to\s*[""“”'‘’]?\s*(.+?)\s*[""“”'‘’]?\s*\?\s*Apps\s*:",RegexOptions.IgnoreCase|RegexOptions.Singleline);
        if(m.Success)return String.Equals(Regex.Replace(m.Groups[1].Value.Trim(),@"\s+"," "),wanted,StringComparison.OrdinalIgnoreCase);
        return Regex.IsMatch(wanted,@"^Container \d+$")&&s.Contains("switchto"+Norm(wanted)+"appsinstagramalllisted");
    }
    async Task Switch(string name){await SelectContainer(name);await Instagram();}
    async Task SelectContainer(string name){
        var row=await Search(name);
        if(row!=null){
            Note("Overujem výber   ·   "+name);
            await Tap(row.x,row.y);
            Hit button=null;
            for(int i=0;i<4&&button==null;i++){
                if(i>0)await Delay(450);
                var modal=await ReadPage(true);
                if(Confirm(modal,name))button=modal.lines.FirstOrDefault(h=>h.s=="switch"&&h.x>.55f&&h.x<.84f&&h.y>.55f&&h.y<.66f);
            }
            if(button==null)throw new IOException("Neviem overiť "+name+" a Instagram v dialógu. Nič som nepotvrdil. Skontroluj obraz a prípadne zvoľ Cancel.");
            await Tap(button.x,button.y);await Delay(1250);
            current="";Render();await ReadTop();
            if(current!=name){await Delay(850);await ReadTop();}
        }
        if(current!=name)throw new IOException("Aktívny kontajner sa nezhoduje. Instagram som neotvoril.");
        Note("Overené   ·   "+name);
    }
    async Task Instagram(){
        Note("Otváram Instagram…");
        await Tap(.5f,.5f,4);await Delay(450);await Open("instagram");
        var end=await ReadPage();
        if(end.Has("Filza")||end.Doritos)throw new IOException("Skontroluj otvorenie Instagramu.");
        Note("Instagram otvorený. Prihlásenie ostáva na tebe.");
    }
    [STAThread] static int Main(string[] args){
        if(args.Contains("--test")){
            var p=new Page{dialog="Switch Container Switch to Container 2? Apps: Instagram All listed apps Cancel Switch"};
            if(!Confirm(p,"Container 2")||Confirm(p,"Container 21")||Confirm(p,"Container 1"))return 1;
            p.dialog=p.dialog.Replace("Instagram","Reddit");if(Confirm(p,"Container 2"))return 2;
            if(!PlanTests())return 3;
            Console.WriteLine("PASS exact name and app guards");return 0;
        }
        Application.EnableVisualStyles();
        using(var mutex=new Mutex(false,"Local\\iBridgeChain12")){
            if(!mutex.WaitOne(0))return 1;
            Application.Run(new MultiBridge());
        }
        return 0;
    }
}
