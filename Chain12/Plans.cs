using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Web.Script.Serialization;

partial class MultiBridge {
    public class Step {
        public string Op="",Target="";
        public int Seconds;
        public override string ToString(){return Op=="Kontajner"?Op+"   ·   "+Target:Op=="Čakať"?Op+"   "+Seconds+" s":Op;}
    }
    public class Plan {
        public string Name="",State="Uložené";
        public List<Step> Steps=new List<Step>();
        public long Due;
        public bool Daily,Armed;
        public override string ToString(){return (Armed?new DateTime(Due).ToString("dd.MM HH:mm")+"   ":"")+Name;}
    }
    static string[] commands={"Otvoriť Doritos","Kontajner","Otvoriť Instagram","Čakať","Domov","Ručná pauza","Letový režim · 10 s"};
    bool manual,executing,loading,fault;
    Label progress;
    TextBox title=new TextBox();
    ComboBox saved=new ComboBox(),op=new ComboBox();
    NumericUpDown seconds=new NumericUpDown{Minimum=1,Maximum=3600,Value=5};
    DateTimePicker due=new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="dd.MM.yyyy   HH:mm",ShowUpDown=true};
    CheckBox daily=new CheckBox{Text="Denne"};
    ListBox steps=new ListBox{IntegralHeight=false,BorderStyle=BorderStyle.None};
    List<Plan> plans=new List<Plan>();
    Timer clock=new Timer{Interval=1000};
    string PlanFile{get{return Path.Combine(folder,"chains.json");}}
    JavaScriptSerializer json=new JavaScriptSerializer();
    Button ActionButton(string txt,int x,int y,int width,Action action,bool primary=false){
        var b=B(txt,x,y,width,primary?Color.FromArgb(10,109,84):field,()=>{
            try{if(fault)throw new IOException("Chyba súboru chains.json. Pôvodný súbor ostal zachovaný.");
                if(executing)throw new IOException("Najprv dokonči alebo zastav postup.");action();}
            catch(Exception e){progress.Text=e.Message;}
        });b.Height=34;return b;
    }
    void BuildPlans(){
        int x=870;
        L("Postupy",x,16,203,36,17,Color.White);
        ActionButton("+ Nový",1113,15,99,NewPlan);
        saved.DropDownStyle=op.DropDownStyle=ComboBoxStyle.DropDownList;
        Put(saved,x,62,342,29);
        saved.SelectedIndexChanged+=(s,e)=>{if(!loading&&saved.SelectedItem!=null)Edit((Plan)saved.SelectedItem);};
        L("Názov",x,103,64,25,10,Color.Silver);Put(title,943,99,269,29);title.MaxLength=45;
        Put(steps,x,139,342,150);
        foreach(Control c in new Control[]{title,steps,op,saved,seconds}){c.BackColor=field;c.ForeColor=Color.White;}
        op.Items.AddRange(commands);Put(op,x,300,172,29);Put(seconds,1049,300,65,28);
        op.SelectedIndexChanged+=(s,e)=>seconds.Enabled=op.SelectedIndex==3;op.SelectedIndex=0;op.DropDownWidth=230;
        ActionButton("Pridať",1121,296,91,AddStep,true);
        ActionButton("Hore",x,340,65,()=>MoveStep(-1));
        ActionButton("Dole",941,340,65,()=>MoveStep(1));
        ActionButton("Odobrať",1012,340,86,()=>{if(steps.SelectedIndex>=0)steps.Items.RemoveAt(steps.SelectedIndex);});
        ActionButton("Šablóna",1104,340,108,Template);
        Put(due,x,390,219,28);Put(daily,1100,389,110,29);
        ActionButton("Uložiť",x,432,106,()=>Save(false));
        ActionButton("Naplánovať",982,432,123,()=>Save(true),true);
        ActionButton("Zrušiť čas",1111,432,101,Disarm);
        ActionButton("Spustiť teraz",x,477,342,RunDraft,true);
        progress=L("",x,525,342,73,10,mint);
        L("Čas podľa Windows  ·  panel musí zostať otvorený",x,607,348,42,9,Color.Silver);
        clock.Tick+=(s,e)=>Tick();
    }
    void LoadPlans(){
        try{
            Directory.CreateDirectory(folder);
            if(File.Exists(PlanFile))plans=json.Deserialize<List<Plan>>(File.ReadAllText(PlanFile));
            if(plans==null||plans.Any(p=>p==null||p.Steps==null||p.Due<DateTimePicker.MinimumDateTime.Ticks||p.Due>DateTimePicker.MaximumDateTime.Ticks))throw new IOException();
            RefreshPlans(plans.FirstOrDefault());if(plans.Count==0)NewPlan();else Edit(plans[0]);clock.Start();
        }catch{fault=true;progress.Text="Nepodarilo sa prečítať chains.json. Plánovanie je vypnuté.";}
    }
    void Persist(){
        try{
            string tmp=PlanFile+".tmp";File.WriteAllText(tmp,json.Serialize(plans));
            if(File.Exists(PlanFile))File.Replace(tmp,PlanFile,null);else File.Move(tmp,PlanFile);
        }catch{clock.Stop();fault=true;throw new IOException("Plány sa neuložili. Časovač je vypnutý.");}
    }
    void RefreshPlans(Plan p){
        loading=true;saved.Items.Clear();saved.Items.AddRange(plans.ToArray());saved.SelectedItem=p;loading=false;
    }
    void NewPlan(){
        saved.SelectedIndex=-1;Edit(new Plan{Name="Postup "+(plans.Count+1),Due=DateTime.Now.AddMinutes(10).Ticks});
        progress.Text="Vyber kontajner vľavo a klikni na Šablóna alebo pridaj kroky jednotlivo.";
    }
    void Edit(Plan p){
        title.Text=p.Name;steps.Items.Clear();steps.Items.AddRange(p.Steps.ToArray());due.Value=new DateTime(p.Due);daily.Checked=p.Daily;
        progress.Text=p.Armed?"Naplánované na "+due.Value.ToString("dd.MM.yyyy HH:mm")+(p.Daily?" denne":""):p.State;
    }
    string Pick(){var s=names.SelectedItem as string;if(String.IsNullOrEmpty(s))throw new IOException("Najprv vyber kontajner vľavo.");return s;}
    void AddStep(){
        var s=new Step{Op=(string)op.SelectedItem};
        if(s.Op==commands[1])s.Target=Pick();if(s.Op==commands[3])s.Seconds=(int)seconds.Value;
        steps.SelectedIndex=steps.Items.Add(s);progress.Text="Krok pridaný. Poradie upravíš cez Hore a Dole.";
    }
    void Template(){
        string t=Pick();
        if(steps.Items.Count>0&&MessageBox.Show("Nahradiť rozpísané kroky šablónou?","Postup",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        steps.Items.Clear();title.Text=t+" · Instagram";
        steps.Items.AddRange(new[]{new Step{Op=commands[0]},new Step{Op=commands[1],Target=t},new Step{Op=commands[2]}});
        progress.Text="Šablóna pripravená. Dátum a čas aktivuješ cez Naplánovať.";
    }
    void MoveStep(int d){int i=steps.SelectedIndex,j=i+d;if(i<0||j<0||j>=steps.Items.Count)return;var s=steps.Items[i];steps.Items.RemoveAt(i);steps.Items.Insert(j,s);steps.SelectedIndex=j;}
    static void Validate(Plan p){
        if(String.IsNullOrWhiteSpace(p.Name)||p.Steps.Count<1||p.Steps.Count>50)throw new IOException("Zadaj názov a 1 až 50 krokov.");
        foreach(var s in p.Steps)if(s==null||!commands.Contains(s.Op)||s.Op==commands[1]&&String.IsNullOrWhiteSpace(s.Target)||s.Op==commands[3]&&(s.Seconds<1||s.Seconds>3600))throw new IOException("Neplatný krok.");
    }
    Plan Draft(){
        var d=due.Value;var p=new Plan{Name=title.Text.Trim(),Steps=steps.Items.Cast<Step>().ToList(),Daily=daily.Checked,Due=new DateTime(d.Year,d.Month,d.Day,d.Hour,d.Minute,0).Ticks};
        Validate(p);return p;
    }
    void Save(bool arm){
        var draft=Draft();var selected=saved.SelectedItem as Plan;
        if(plans.Any(x=>x!=selected&&String.Equals(x.Name,draft.Name,StringComparison.OrdinalIgnoreCase)))throw new IOException("Názov už existuje. Vyber uložený postup alebo ho premenuj.");
        if(arm&&draft.Due<=DateTime.Now.Ticks)throw new IOException("Vyber budúci dátum a čas.");
        if(!arm&&selected!=null&&selected.Armed)throw new IOException("Použi Naplánovať alebo najprv Zrušiť čas.");
        draft.Armed=arm;if(selected==null)plans.Add(draft);else plans[plans.IndexOf(selected)]=draft;
        Persist();RefreshPlans(draft);Edit(draft);
    }
    void Disarm(){
        var p=saved.SelectedItem as Plan;if(p==null)throw new IOException("Vyber uložený postup.");
        p.Armed=false;p.State="Čas vypnutý";Persist();RefreshPlans(p);progress.Text=p.State;
    }
    static bool Claim(Plan p,DateTime now){
        if(!p.Armed||p.Due>now.Ticks)return false;
        DateTime time=new DateTime(p.Due);
        if(p.Daily){var next=now.Date+time.TimeOfDay;p.Due=(next<=now?next.AddDays(1):next).Ticks;}else p.Armed=false;
        if(now-time>TimeSpan.FromMinutes(2)){p.State="Zmeškané";return false;}
        p.State="Spustené";return true;
    }
    void Tick(){
        if(fault||stop!=null||IsDisposed)return;
        var now=DateTime.Now;var p=plans.Where(x=>x.Armed&&x.Due<=now.Ticks).OrderBy(x=>x.Due).FirstOrDefault();if(p==null)return;
        try{
            bool launch=Claim(p,now);Persist();RefreshPlans(saved.SelectedItem as Plan);
            if(launch)Start(()=>Execute(p));else progress.Text=p.Name+" · "+p.State;
        }catch(Exception e){progress.Text=e.Message;}
    }
    void RunDraft(){var p=Draft();if(stop!=null)throw new IOException("Počkaj na dokončenie pripojenia.");Start(()=>Execute(p));}
    async Task Gate(string prompt="Vykonaj ručný krok na telefóne a potom pokračuj.",string accept="Pokračovať"){
        manual=true;
        try{
            using(var f=new Form{Text="Ručná pauza",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(340,125),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                var done=new TaskCompletionSource<bool>();bool ok=false;
                var b=new Button{Text=accept,Left=172,Top=73,Width=150,Height=35};
                var no=new Button{Text="Zastaviť",Left=15,Top=73,Width=145,Height=35};
                f.Controls.AddRange(new Control[]{new Label{Text=prompt,Left=16,Top=14,Width=305,Height=48},b,no});
                b.Click+=(s,e)=>{ok=true;f.Close();};no.Click+=(s,e)=>f.Close();
                f.CancelButton=no;f.FormClosed+=(s,e)=>done.TrySetResult(ok);f.Show(this);
                using(stop.Token.Register(()=>{if(!f.IsDisposed)f.BeginInvoke((Action)f.Close);})){if(!await done.Task)throw new OperationCanceledException();}
            }
        }finally{manual=false;}
    }
    static async Task FlightPause(Func<string,string,Task> gate,Func<int,Task> wait,Action<int> show){
        await gate("Na iPhone zapni letový režim. Po potvrdení začne odpočet 10 sekúnd.","Zapol som");
        for(int i=10;i>0;i--){show(i);await wait(1000);}
        show(0);
        await gate("Teraz vypni letový režim na iPhone. Ďalší krok sa spustí až po potvrdení.","Vypol som");
    }
    async Task Flight(){
        progress.Text="Zapni letový režim na iPhone a potvrď.";
        try{
            await FlightPause(Gate,Delay,i=>progress.Text=i>0?"Letový režim · zostáva "+i+" s":"Vypni letový režim a potvrď.");
        }catch(OperationCanceledException){
            MessageBox.Show(this,"Skontroluj, či je letový režim na iPhone vypnutý.","Postup zastavený");
            throw;
        }
    }
    async Task Execute(Plan p){
        executing=true;
        try{
            Validate(p);if(phone==null||!phone.ready)await Connect();await Identity();
            for(int i=0;i<p.Steps.Count;i++){
                Check();var s=p.Steps[i];progress.Text=p.Name+"   ·   "+(i+1)+" / "+p.Steps.Count+"\n"+s;
                switch(Array.IndexOf(commands,s.Op)){
                    case 0:await ReadTop();break;
                    case 1:await SelectContainer(s.Target);break;
                    case 2:await Instagram();break;
                    case 3:await Delay(s.Seconds*1000);break;
                    case 4:await Tap(.5f,.5f,4);break;
                    case 5:await Gate();break;case 6:await Flight();break;
                }
            }
            p.State="Hotovo";progress.Text=p.Name+"   ·   hotovo";
        }catch(Exception e){p.State=e is OperationCanceledException?"Zastavené":"Chyba";progress.Text=p.State+" · "+p.Name;throw;}
        finally{executing=false;if(plans.Contains(p))Persist();}
    }
    static bool PlanTests(){
        var now=new DateTime(2026,1,1,16,30,0);
        var p=new Plan{Name="Test",Due=now.Ticks,Armed=true,Steps=new List<Step>{new Step{Op=commands[3],Seconds=5},new Step{Op=commands[1],Target="Container 8"}}};
        int ms=0,gates=0,left=11;
        FlightPause((msg,key)=>{if(ms!=gates*10000)throw new Exception();gates++;return Task.FromResult(true);},
            n=>{ms+=n;return Task.FromResult(true);},i=>{if(i!=--left)throw new Exception();}).GetAwaiter().GetResult();
        if(gates!=2||ms!=10000||left!=0)return false;
        p.Steps.Add(new Step{Op=commands[6]});
        var js=new JavaScriptSerializer();p=js.Deserialize<Plan>(js.Serialize(p));Validate(p);
        if(p.Steps[1].Target!="Container 8"||p.Steps[0].Seconds!=5||Claim(p,now.AddSeconds(-1))||!Claim(p,now)||Claim(p,now))return false;
        p.Armed=p.Daily=true;if(!Claim(p,now)||p.Due!=now.AddDays(1).Ticks||Claim(p,now))return false;
        p.Due=now.AddMinutes(-3).Ticks;return !Claim(p,now)&&p.State=="Zmeškané";
    }
}
