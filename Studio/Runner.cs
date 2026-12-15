using System;
using System.IO;
using System.Net;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Windows.Forms;
partial class MultiBridge {
    partial class StudioWindow {
        readonly Queue<Job> waiting=new Queue<Job>();
        CancellationTokenSource cancel;
        Job active;
        Phone target;
        bool busyQueue,manual;
        Metadata Device(){
            var matches=owner.known.Values.Where(d=>d.Model=="iPhone13,3"&&(String.IsNullOrEmpty(data.Identity)||d.Identity==data.Identity)).ToArray();
            if(matches.Length!=1)throw new IOException("Pripoj pôvodný 12 Pro a klikni Obnoviť.");
            if(String.IsNullOrEmpty(data.Identity)){data.Identity=matches[0].Identity;Persist();}
            return matches[0];
        }
        Phone ScreenPhone(){
            int id=Device().Id;
            var p=owner.phones.FirstOrDefault(d=>d.id==id&&d.ready);
            if(p==null)throw new IOException("Označ 12 Pro a klikni Otvoriť okná.");
            if(p.w>=p.h)throw new IOException("Otoč 12 Pro na výšku.");
            return p;
        }
        internal void DeviceStatus(){
            try{var d=Device();status.Text="iPhone 12 Pro   •   USB "+d.Id+(owner.phones.Any(p=>p.id==d.Id&&p.ready)?"   •   obraz pripojený":"   •   čakám na okno");}
            catch{status.Text="Plánovač čaká na iPhone 12 Pro";}
        }
        bool Busy(Job j){return j!=null&&(j==active||waiting.Contains(j));}
        internal void Interrupt(Phone phone){if(!manual&&active!=null&&target==phone)CancelAll();}
        void CancelAll(){
            if(cancel!=null)cancel.Cancel();
            while(waiting.Count>0)waiting.Dequeue().State="Zastavené";
            if(!quit){Persist();RefreshPlans();Say("Fronta zastavená. Budúce časy vypneš cez Vypnúť čas.");}
        }
        void AddJob(Job j){
            if(Busy(j))return;
            j.State="Vo fronte";waiting.Enqueue(j);
        }
        void QueueSelection(){
            if(tasks.SelectedItems.Count==0)throw new IOException("Vyber pripnuté úlohy.");
            foreach(Job j in tasks.SelectedItems)AddJob(j);
            Pump();
        }
        async void RunEditor(){try{var j=await Prepare();AddJob(j);Pump();}catch(Exception e){Say(e.Message);}}
        void TickClock(){
            if(locked||quit)return;
            var now=DateTime.Now;
            bool update=false;
            foreach(var j in data.Jobs.Where(x=>x.Armed&&x.Due<=now.Ticks).OrderBy(x=>x.Due)){
                update=true;DateTime at=new DateTime(j.Due);
                if(j.Daily)j.Due=NextTime(at.Hour,at.Minute,now).Ticks;else j.Armed=false;
                if(now-at>TimeSpan.FromMinutes(2)){j.State="Zmeškané";continue;}
                AddJob(j);
            }
            if(update)try{Persist();RefreshPlans();Pump();}catch(Exception e){locked=true;Say(e.Message);}
        }
        async void Pump(){
            if(busyQueue||quit||locked)return;
            busyQueue=true;
            try{
                while(waiting.Count>0&&!quit){
                    active=waiting.Dequeue();active.State="Beží";cancel=new CancellationTokenSource();
                    try{
                        Persist();RefreshPlans();
                        if(owner.phones.Any(x=>x.navigating))throw new IOException("Prebieha ovládanie telefónu.");
                        if(owner.group.Checked)throw new IOException("Najprv vypni spoločné ovládanie.");
                        target=ScreenPhone();
                        var id=Device();
                        var current=await Task.Run(()=>Discover());
                        if(!current.Any(x=>x.Id==id.Id&&x.Identity==id.Identity&&x.Model=="iPhone13,3"))throw new IOException("Iný telefón.");
                        Check();
                        if(active.Media!=""&&active.Hash!=await Task.Run(()=>Digest(active.Media)))throw new IOException("Médium sa zmenilo.");
                        target.highDetail=true;target.RefreshScreen();
                        Say(active.Name+" • "+active.Mode);
                        await RunSteps(active);
                        active.State="Dokončené";Say(active.Name+" • hotovo");
                    }catch(Exception e){
                        active.State=e is OperationCanceledException?"Zastavené":"Skontrolovať";
                        Say(active.Name+" • "+e.Message);
                        while(waiting.Count>0)waiting.Dequeue().State="Pozastavené";
                    }finally{
                        if(target!=null)target.highDetail=false;
                        target=null;active=null;cancel.Dispose();cancel=null;
                        if(!quit){Persist();RefreshPlans();}
                    }
                }
            }catch(Exception e){locked=true;Say(e.Message);}
            finally{busyQueue=false;}
        }
        void Check(){
            cancel.Token.ThrowIfCancellationRequested();
            if(quit||owner.group.Checked||target!=ScreenPhone()||!target.ready)throw new IOException("Zmena pripojenia. Zastavujem.");
        }
        async Task Pause(int ms){Check();await Task.Delay(ms,cancel.Token);Check();}
        async Task Tap(float x,float y,int button=1){
            Check();target.Touch(button,x,y);
            try{await Pause(65);}finally{if(target.ready)target.Touch(0,x,y);}
            await Pause(550);await Observe();
        }
        async Task Swipe(float x,float y,float end,int duration=340,int hold=0){
            Check();target.Touch(1,x,y);float at=y;
            try{
                for(int n=1;n<=16;n++){
                    await Pause(duration/16);float u=n/16f;at=y+(end-y)*u*u*(3-2*u);
                    target.Touch(1,x,at);
                }
                if(hold>0)await Pause(hold);
            }finally{if(target.ready)target.Touch(0,x,at);}
            await Pause(550);await Observe();
        }
        class Hit{public string Text;public float X,Y;}
        async Task<List<Hit>> ReadScreen(Phone p){
            using(var bitmap=p.Snapshot()){
                return await Task.Run(()=>{
                    var found=new List<Hit>();
                    foreach(var line in Reader.Scan(bitmap).Lines){
                        if(line.Words.Count==0)continue;
                        var r=line.Words[0].BoundingRect;var last=line.Words[line.Words.Count-1].BoundingRect;
                        found.Add(new Hit{Text=line.Text.Trim(),X=(float)((r.X+last.X+last.Width)/2/bitmap.Width),Y=(float)((r.Y+r.Height/2)/bitmap.Height)});
                    }
                    return found;
                });
            }
        }
        async void ReadOnly(){
            try{
                var p=ScreenPhone();p.highDetail=true;
                try{p.RefreshScreen();await Task.Delay(750);var lines=await ReadScreen(p);Say("OCR lokálne • "+lines.Count+" riadkov");MessageBox.Show(String.Join("\n",lines.Select(x=>x.Text).Take(45)),"12 Pro • OCR");}
                finally{if(p!=target)p.highDetail=false;}
            }catch(Exception e){Say(e.Message);}
        }
        static bool Match(string a,string b){return String.Equals(a.Trim().TrimStart('@'),b.Trim().TrimStart('@'),StringComparison.OrdinalIgnoreCase);}
        async Task<bool> Find(string[] labels,bool click){
            Check();int before=target.frames;target.RefreshScreen();
            for(int i=0;i<20&&before==target.frames;i++)await Pause(100);
            if(before==target.frames)throw new IOException("Obraz nebol obnovený.");
            Check();var lines=await ReadScreen(target);Check();
            var matches=lines.Where(h=>labels.Any(text=>Match(h.Text,text))).ToList();
            if(matches.Count!=1)return false;
            if(click)await Tap(matches[0].X,matches[0].Y);
            return true;
        }
        async Task Manual(string text){
            Check();Say(text);
            manual=true;
            var gate=new TaskCompletionSource<bool>();
            using(var dialog=new Form{Text="12 Pro • kontrola",ClientSize=new Size(390,219),StartPosition=FormStartPosition.CenterScreen,TopMost=true,Font=new Font("Segoe UI",10)}){
                var message=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Text=text,Left=12,Top=12,Width=365,Height=145};
                var yes=new Button{Text="Pokračovať",Left=207,Top=168,Width=170,Height=39};
                var no=new Button{Text="Zastaviť",Left=12,Top=168,Width=170,Height=39};
                dialog.Controls.AddRange(new Control[]{message,no,yes});
                bool accepted=false;
                yes.Click+=(x,y)=>{accepted=true;dialog.Close();};
                no.Click+=(x,y)=>dialog.Close();
                dialog.FormClosed+=(x,y)=>gate.TrySetResult(accepted);
                dialog.Show();
                try{using(cancel.Token.Register(()=>{if(!dialog.IsDisposed)dialog.BeginInvoke((Action)dialog.Close);}))
                    if(!await gate.Task)throw new OperationCanceledException();}
                finally{manual=false;}
            }
            await Pause(350);await Observe();
        }
        async Task HomeScreen(){await Tap(.5f,.5f,4);await Pause(420);}
        async Task OpenApp(string label){
            await HomeScreen();
            if(!await Find(new[]{label},true)){
                await Swipe(.49f,.31f,.68f);
                if(await Find(new[]{"Search","Hľadať","Vyhľadať","Search iPhone"},false)){
                    foreach(char c in label.ToLowerInvariant()){Check();target.Key(c,true);target.Key(c,false);await Pause(60);}
                    await Pause(650);
                }
                if(!await Find(new[]{label},true))await Manual("Otvor "+label+" na 12 Pro a potvrď.");
            }
            await Pause(900);
        }
        async Task CloseInstagram(){
            await Swipe(.5f,.997f,.49f,350,450);
            await Manual("Over, že uprostred prepínača je karta Instagramu. Po OK ju potiahnem nahor.");
            await Swipe(.5f,.58f,.05f,250);
        }
        async Task RunSteps(Job j){
            await Pause(350);
            if(j.Mode==modes[4]){await HomeScreen();return;}
            if(j.Mode==modes[5]){await Swipe(.5f,.997f,.49f,350,460);return;}
            if(j.Mode==modes[7]){await Observe();Say("OCR • "+(await ReadScreen(target)).Count+" riadkov");return;}
            if(j.Mode==modes[6]){await CloseInstagram();return;}
            if(j.Mode==modes[2]||j.Mode==modes[3]){
                await OpenApp("Doritos Legacy");
                string selection=String.IsNullOrWhiteSpace(j.Container)?j.Profile:j.Container;
                await Manual("V Doritos otvor Containers. Vyber "+selection+" a potvrď Switch. Pokračuj, keď ho vidíš v Current Session.");
                var card=(await ReadScreen(target)).Where(x=>x.Y<.36f).ToArray();
                if(!card.Any(x=>Match(x.Text,selection))||!card.Any(x=>Match(x.Text,"Active")))
                    await Manual("Horná karta nepotvrdila "+selection+" ako Active. Skontroluj názov pred otvorením Instagramu.");
            }
            await OpenApp("Instagram");
            if(j.Mode==modes[1]||j.Scrolls>0){
                if(!await Find(new[]{"Reels","Reelky"},true))await Manual("Otvor kartu Reels.");
                await Pause(1000);
                if(!await Find(new[]{"Reels","Reelky"},false))await Manual("Potvrď, že je otvorený prehrávač Reels.");
                for(int k=0;k<j.Scrolls;k++){await Swipe(.48f,.78f,.26f,275);await Pause(2400);}
            }
            if(j.Mode!=modes[3])return;
            await Manual("Otvor svoj profil. Skontrolujem meno @"+j.Profile+".");
            if(!await Find(new[]{j.Profile},false))await Manual("OCR nepotvrdilo @"+j.Profile+". Pokračuj iba ak ide o tento profil.");
            if(j.Hash!=await Task.Run(()=>Digest(j.Media)))throw new IOException("Súbor sa zmenil.");
            await Manual("Vytvor Reel s presným súborom "+Path.GetFileName(j.Media)+". Vyber ho ručne vo Fotkách. Otvor prázdne pole popisu. OK vloží popis.");
            if(j.Caption.Length>0){Check();target.PasteText(j.Caption);await Pause(350);target.CmdV();await Pause(500);await Observe();}
            await Manual("Skontroluj @"+j.Profile+", video "+Path.GetFileName(j.Media)+" a popis:\n"+j.Caption+"\n\nZverejnenie vykonaj ručne v Instagrame. Pokračuj po dokončení. Potom otvorím prepínač na zavretie Instagramu.");
            await CloseInstagram();
        }
        internal async Task<int> VerifyRead(){
            var p=ScreenPhone();
            if(p==null||Device().Model!="iPhone13,3")throw new IOException();
            p.highDetail=true;
            try{
                int prev=p.frames;p.RefreshScreen();
                for(int n=0;n<40&&p.frames==prev;n++)await Task.Delay(100);
                if(p.frames==prev)throw new IOException("No refresh");
                return (await ReadScreen(p)).Count;
            }finally{p.highDetail=false;}
        }
        async void Interpret(){
            try{
                var j=Editor();
                if(ai.Checked){
                    Say("Spracúvam lokálne cez Ollama…");
                    var input=prompt.Text;
                    string result=await Task.Run(()=>Local(input));
                    j=MergeSuggestion(input,result,j);
                }else j=Parse(prompt.Text,j);
                var matched=data.Media.Where(f=>j.Prompt.IndexOf(Path.GetFileName(f),StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                if(matched.Length==1)j.Media=matched[0];
                if(matched.Length>1)throw new IOException("Viac zhôd. Vyber jeden súbor.");
                LoadJob(j);Say("Skontroluj návrh vrátane času a profilu, potom ho ulož alebo spusti.");
            }catch(Exception e){Say(ai.Checked?"Lokálny model nedostupný alebo neplatný návrh. Vypni AI pre príkazy bez modelu. "+e.Message:e.Message);}
        }
        internal static Job MergeSuggestion(string input,string result,Job current){
            var candidate=current.Copy();
            try{return Parse(input,candidate);}
            catch(IOException){
                // Parse has already extracted the user's explicit parameters.
                // Only infer a missing action, never model-generated targets or schedule.
                candidate.Mode=Parse(result,new Job()).Mode;
                candidate.Prompt=input;
                candidate.Daily=Regex.IsMatch(input,"denne|každý deň|daily",RegexOptions.IgnoreCase);
                return candidate;
            }
        }
        static string Local(string prompt){
            if(prompt.Length>1800)throw new IOException("Príkaz je príliš dlhý.");
            var js=new JavaScriptSerializer();
            var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/generate");
            req.Method="POST";req.Timeout=60000;req.Proxy=null;req.AllowAutoRedirect=false;req.ContentType="application/json";
            var bytes=Encoding.UTF8.GetBytes(js.Serialize(new {model="qwen2.5:0.5b",stream=false,format="json",options=new {temperature=0,num_predict=180},
                system="Parse a Slovak or English iPhone command. Return JSON with field command, a single canonical English sentence. Use only these actions: Instagram, Doritos, Reels, post, home, close Instagram. Preserve @profile, HH:mm, number of scrolls e.g. 3x, daily and exact caption in quotes. No invented parameters.",prompt=prompt}));
            using(var body=req.GetRequestStream())body.Write(bytes,0,bytes.Length);
            using(var r=req.GetResponse())using(var sr=new StreamReader(r.GetResponseStream())){
                var answer=js.Deserialize<Dictionary<string,object>>(sr.ReadToEnd());
                return js.Deserialize<Dictionary<string,string>>((string)answer["response"])["command"];
            }
        }
    }
    static int SelfTest(){
        var j=Parse("o 16:30 otvor Doritos pre @kolo2, 3 reels a postni video caption \"Ahoj svet\"",new Job());
        if(j.Mode!=modes[3]||j.Profile!="kolo2"||j.Scrolls!=3||j.Caption!="Ahoj svet"||new DateTime(j.Due).Hour!=16||new DateTime(j.Due).Minute!=30)return 1;
        var merged=StudioWindow.MergeSuggestion("O 16:30 otvor Instagram pre @kolo2 a posun 3 reels. Container 3","Instagram",new Job());
        if(merged.Profile!="kolo2"||merged.Container!="Container 3"||merged.Scrolls!=3||new DateTime(merged.Due).Hour!=16||new DateTime(merged.Due).Minute!=30)return 6;
        if(NextTime(15,0,new DateTime(2026,1,1,16,0,0)).Day!=2)return 2;
        if(new Metadata{Model="iPhone13,3"}.Name!="iPhone 12 Pro")return 3;
        var snap=new JavaScriptSerializer();var saved=new Saved();saved.Jobs.Add(j);
        if(snap.Deserialize<Saved>(snap.Serialize(saved)).Jobs[0].Profile!="kolo2")return 4;
        using(var b=new Bitmap(500,100)){
            using(var g=Graphics.FromImage(b)){g.Clear(Color.White);g.DrawString("Instagram Reels",new Font("Arial",24),Brushes.Black,5,10);}
            if(!Reader.Scan(b).Text.Contains("Instagram"))return 5;
        }
        Console.WriteLine("PASS parser, schedule, identity, persistence, Windows OCR");return 0;
    }
}
