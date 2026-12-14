using System;
using System.IO;
using System.Text;
using System.Net;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Security.Cryptography;

partial class MultiBridge {
    public class Job {
        public string Container="",Name="",Profile="",Media="",Hash="",Caption="",Prompt="",Mode="Instagram",State="Uložené";
        public int Scrolls;
        public bool Daily,Armed;
        public long Due;
        public override string ToString(){return (Armed?new DateTime(Due).ToString("dd.MM HH:mm")+(Daily?" ↻":""):"★")+"   "+Name+"   ·   "+State;}
        public Job Copy(){return (Job)MemberwiseClone();}
    }
    class Saved {public List<Job> Jobs=new List<Job>();public List<string> Media=new List<string>();public string Identity="";}
    static string Digest(string f){using(var s=File.OpenRead(f))using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");}
    static string[] modes={"Instagram","Reels","Doritos → Instagram","Pripraviť Reel","Domov","Prepínač aplikácií","Zavrieť Instagram","Prečítať displej"};
    static string[] formats={".jpg",".jpeg",".png",".heic",".mp4",".m4v",".mov"};
    static DateTime NextTime(int hour,int minute,DateTime now){
        var next=now.Date.AddHours(hour).AddMinutes(minute);
        return next<=now?next.AddDays(1):next;
    }
    static Job Parse(string input,Job j){
        string s=input.ToLowerInvariant();
        var when=Regex.Match(s,@"\b([01]?\d|2[0-3]):([0-5]\d)\b");
        if(when.Success)j.Due=NextTime(int.Parse(when.Groups[1].Value),int.Parse(when.Groups[2].Value),DateTime.Now).Ticks;
        var prof=Regex.Match(input,@"(?:@|(?:profil|konto|profile)\s*[:=]?\s*[""']?)([a-zA-Z0-9._]{1,30})",RegexOptions.IgnoreCase);
        if(prof.Success)j.Profile=prof.Groups[1].Value;
        var box=Regex.Match(input,@"\bContainer\s+\d+\b",RegexOptions.IgnoreCase);
        if(box.Success)j.Container=box.Value;
        var count=Regex.Match(s,@"\b(\d{1,2})\s*(x|krát|krat|reels?|scroll)");
        if(count.Success)j.Scrolls=Math.Min(30,int.Parse(count.Groups[1].Value));
        else if(s.Contains("scroll")&&j.Scrolls==0)j.Scrolls=1;
        var cap=Regex.Match(input,@"(?:popis|caption)\s*[:=]?\s*[""“](.+?)[""”]",RegexOptions.IgnoreCase);
        if(cap.Success)j.Caption=cap.Groups[1].Value;
        if(Regex.IsMatch(s,@"post|zverej|publ|pridať video|nahrať video"))j.Mode=modes[3];
        else if(s.Contains("doritos")||s.Contains("container"))j.Mode=modes[2];
        else if(s.Contains("zavri")||s.Contains("zatvor")||s.Contains("close instagram"))j.Mode=modes[6];
        else if(s.Contains("reel")||s.Contains("scroll"))j.Mode=modes[1];
        else if(s.Contains("domov")||s.Contains("home"))j.Mode=modes[4];
        else if(s.Contains("prepínač"))j.Mode=modes[5];
        else if(s.Contains("displej")||s.Contains("ocr"))j.Mode=modes[7];
        else if(s.Contains("instagram")||Regex.IsMatch(s,@"\big\b"))j.Mode=modes[0];
        else throw new IOException("Neznámy príkaz. Vyber postup v zozname.");
        j.Daily=s.Contains("denne")||s.Contains("každý deň")||s.Contains("daily");
        j.Prompt=input;return j;
    }
    partial class StudioWindow:Form {
        MultiBridge owner;
        readonly string root=Path.Combine(readcheck?Path.GetTempPath():Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),readcheck?"iBridge-check-"+Guid.NewGuid().ToString("N"):"iBridgeStudio");
        string StorePath{get{return Path.Combine(root,"plans.json");}}
        Saved data=new Saved();
        JavaScriptSerializer json=new JavaScriptSerializer();
        ListBox media=new ListBox(),tasks=new ListBox();
        TextBox container=new TextBox(),name=new TextBox(),caption=new TextBox(),profile=new TextBox(),prompt=new TextBox(),log=new TextBox();
        DateTimePicker due=new DateTimePicker();
        ComboBox mode=new ComboBox();
        NumericUpDown count=new NumericUpDown();
        CheckBox daily=new CheckBox(),ai=new CheckBox();
        Label status=new Label();
        System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=1000};
        bool quit,loading,locked;
        static Color ink=Color.FromArgb(40,43,50), accent=Color.FromArgb(15,116,91);
        T Put<T>(T c,int x,int y,int w,int h) where T:Control{
            if(c is TextBox||c is ListBox||c is ComboBox||c is NumericUpDown){c.BackColor=Color.FromArgb(32,34,40);c.ForeColor=Color.White;}
            if(c is ListBox)(c as ListBox).BorderStyle=BorderStyle.None;
            if(c is TextBox)(c as TextBox).BorderStyle=BorderStyle.FixedSingle;
            if(c is Button)c.Cursor=Cursors.Hand;
            c.SetBounds(x,y,w,h);Controls.Add(c);return c;
        }
        void LabelAt(string s,int x,int y,int w){Put(new Label{Text=s,ForeColor=Color.Gainsboro},x,y,w,23);}
        Button Btn(string s,int x,int y,int w,Action action,bool main=false){
            var b=Put(new Button{FlatStyle=FlatStyle.Flat,Text=s,ForeColor=Color.White,BackColor=main?accent:ink},x,y,w,33);
            b.FlatAppearance.BorderSize=0;b.Click+=(o,e)=>{try{action();}catch(Exception ex){Say(ex.Message);}};return b;
        }
        internal StudioWindow(MultiBridge m){
            owner=m;Font=new Font("Segoe UI",9);BackColor=Color.FromArgb(16,17,21);ForeColor=Color.Gainsboro;
            Text="iBridge Studio   /   Úlohy a médiá";AutoScroll=true;AutoScrollMinSize=new Size(866,645);
            var area=Screen.PrimaryScreen.WorkingArea;ClientSize=new Size(Math.Min(890,area.Width-42),Math.Min(661,area.Height-70));
            StartPosition=FormStartPosition.Manual;Location=new Point(area.Left+14,area.Top+10);
            Put(new Label{Text="Plánovač",Font=new Font("Segoe UI Semibold",16)},16,10,250,37);
            Put(status,267,19,580,27);status.TextAlign=ContentAlignment.TopRight;
            LabelAt("MÉDIÁ    •    súbory, Ctrl+V alebo potiahnutie",18,58,385);
            media.HorizontalScrollbar=true;media.IntegralHeight=false;Put(media,18,83,381,99);
            media.Format+=(o,e)=>e.Value=Path.GetFileName((string)e.ListItem);media.FormattingEnabled=true;
            media.DoubleClick+=(o,e)=>Preview();
            Btn("Pridať",18,189,84,Pick);Btn("Vložiť",108,189,82,PasteMedia);Btn("Náhľad",196,189,90,Preview);Btn("Odobrať",292,189,107,RemoveMedia);
            Btn("12 Pro  →  Filza",18,230,184,()=>SendMedia(true),true);Btn("12 Pro  →  Fotky",209,230,190,()=>SendMedia(false),true);
            LabelAt("FRONTA    /    Ctrl + klik pre viac úloh",18,280,385);
            tasks.SelectionMode=SelectionMode.MultiExtended;tasks.HorizontalScrollbar=true;tasks.IntegralHeight=false;
            Put(tasks,18,305,381,131);tasks.SelectedIndexChanged+=(o,e)=>{if(!loading&&tasks.SelectedItems.Count==1)LoadJob((Job)tasks.SelectedItem);};
            Btn("Spustiť výber",18,444,133,QueueSelection,true);Btn("Naplánovať",157,444,127,Arm);Btn("Vypnúť čas",290,444,109,Disarm);
            Btn("Nová úloha",18,485,112,NewJob);Btn("Vymazať plán",136,485,122,RemoveTask);
            var stop=Btn("STOP  •  Esc",264,485,135,CancelAll);stop.BackColor=Color.Firebrick;
            LabelAt("PRÍKAZ PRE 12 PRO",422,58,218);Put(ai,645,54,208,26);ai.Text="Lokálna AI  /  Ollama";
            prompt.Multiline=true;prompt.ScrollBars=ScrollBars.Vertical;Put(prompt,422,83,423,65);
            Btn("Rozobrať príkaz",422,155,166,Interpret,true);Btn("Prečítať obraz",595,155,135,ReadOnly);Btn("Pomoc",737,155,108,HelpBox);
            LabelAt("Názov úlohy",422,199,146);LabelAt("Instagram",580,199,120);LabelAt("Kontajner",709,199,136);
            Put(name,422,221,148,26);Put(profile,580,221,119,26);Put(container,709,221,136,26);
            LabelAt("Postup",422,254,265);LabelAt("Počet posunov",709,254,136);
            mode.DropDownStyle=ComboBoxStyle.DropDownList;mode.Items.AddRange(modes);Put(mode,422,276,279,28);
            count.Maximum=30;Put(count,709,276,136,28);
            LabelAt("Popis k vybranému médiu",422,311,421);
            caption.Multiline=true;caption.ScrollBars=ScrollBars.Vertical;Put(caption,422,333,423,76);
            due.Format=DateTimePickerFormat.Custom;due.CustomFormat="dd.MM.yyyy   HH:mm";due.ShowUpDown=true;
            Put(due,422,421,213,28);daily.Text="Denne  /  čas PC";Put(daily,647,418,198,28);
            Btn("Uložiť a pripnúť",422,458,157,SaveJob,true);Btn("Spustiť teraz",586,458,135,RunEditor);Btn("Kópia popisu",727,458,118,()=>{if(caption.Text.Length>0)Clipboard.SetText(caption.Text);});
            Put(vision,422,498,235,29);LabelAt("Zverejnenie ručne",685,505,163);
            log.Multiline=true;log.ReadOnly=true;log.ScrollBars=ScrollBars.Vertical;log.BackColor=ink;log.ForeColor=Color.White;
            Put(log,18,537,827,95);
            KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)CancelAll();if(e.Control&&e.KeyCode==Keys.V&&(Clipboard.ContainsFileDropList()||Clipboard.ContainsImage())){e.SuppressKeyPress=true;PasteMedia();}};
            AllowDrop=true;DragEnter+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
            DragDrop+=(s,e)=>AddMedia((string[])e.Data.GetData(DataFormats.FileDrop));
            FormClosing+=(s,e)=>{if(!quit&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
            if(!readcheck)Directory.CreateDirectory(root);
            try{if(File.Exists(StorePath))data=json.Deserialize<Saved>(File.ReadAllText(StorePath));}
            catch{locked=true;Say("Nepodarilo sa prečítať plány. Zápis zablokovaný.");}
            foreach(var j in data.Jobs)if(j.State=="Beží"||j.State=="Vo fronte"){j.State="Prerušené";j.Armed=false;}
            foreach(var path in data.Media)media.Items.Add(path);
            RefreshPlans();NewJob();DeviceStatus();
            timer.Tick+=(o,e)=>TickClock();if(!readcheck)timer.Start();
            Say("Vyber 12 Pro v hlavnom okne a otvor obraz. Plány sa spúšťajú, kým beží Studio.");
        }
        void HelpBox(){MessageBox.Show("Príklad: o 16:30 otvor Doritos pre @kolo2, Instagram, posuň 3 reels a priprav post s caption \"Ahoj\".\n\nRozobrať príkaz iba vyplní návrh. Vyber video, ulož plán a stlač Naplánovať. Ctrl + klik vyberie viac plánov. Spustiť výber ich vykoná zhora nadol. Esc zastaví frontu. Dvojklik na médium otvorí náhľad.\n\nCtrl+V v okne telefónu posiela text. Ctrl+Shift+V iba kopíruje text do telefónu. Nechaj zapnutú synchronizáciu schránky v TrollVNC.","iBridge Studio");}
        internal void ShowPanel(){if(!Visible)Show();WindowState=FormWindowState.Normal;Activate();DeviceStatus();}
        internal void Shutdown(){quit=true;timer.Stop();CancelAll();Close();}
        void Say(string msg){if(IsDisposed)return;if(log.TextLength>12000)log.Clear();log.AppendText(DateTime.Now.ToString("HH:mm:ss")+"   "+msg+Environment.NewLine);owner.Note(msg);}
        void Persist(){
            if(readcheck)return;
            if(locked)throw new IOException("Zápis zablokovaný.");
            string temp=StorePath+".new";
            File.WriteAllText(temp,json.Serialize(data),Encoding.UTF8);
            if(File.Exists(StorePath))File.Replace(temp,StorePath,StorePath+".bak");else File.Move(temp,StorePath);
        }
        void Pick(){using(var p=new OpenFileDialog{Multiselect=true,Filter="Médiá|*.jpg;*.jpeg;*.png;*.heic;*.mov;*.mp4;*.m4v"})if(p.ShowDialog()==DialogResult.OK)AddMedia(p.FileNames);}
        internal void AddMedia(string[] files){
            foreach(var f in files){
                if(!File.Exists(f)||!formats.Contains(Path.GetExtension(f).ToLowerInvariant())){Say("Nepodporovaný formát.");continue;}
                if(!data.Media.Contains(f)){data.Media.Add(f);media.Items.Add(f);}
                media.SelectedItem=f;
            }
            Persist();Say("Médiá sú v lokálnom zozname. Vyber cieľ prenosu.");
        }
        internal void PasteMedia(){
            try{
                if(Clipboard.ContainsFileDropList()){AddMedia(Clipboard.GetFileDropList().Cast<string>().ToArray());return;}
                if(Clipboard.ContainsImage()){
                    string f=Path.Combine(root,"Clipboard-"+DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+".png");
                    using(var image=Clipboard.GetImage())image.Save(f,System.Drawing.Imaging.ImageFormat.Png);
                    AddMedia(new[]{f});return;
                }
                if(Clipboard.ContainsText())caption.Text=Clipboard.GetText();
            }catch(Exception e){Say(e.Message);}
        }
        void Preview(){var f=media.SelectedItem as string;if(File.Exists(f)&&formats.Contains(Path.GetExtension(f).ToLowerInvariant()))Process.Start(new ProcessStartInfo(f){UseShellExecute=true});}
        void RemoveMedia(){var f=media.SelectedItem as string;if(f!=null){media.Items.Remove(f);data.Media.Remove(f);Persist();Say("Odstránené iba zo zoznamu. Súbor zostal na disku.");}}
        async void SendMedia(bool filza){
            try{
                var id=Device().Id;var path=media.SelectedItem as string;if(!File.Exists(path))throw new IOException("Vyber médium.");
                Say("Prenášam "+Path.GetFileName(path)+" na 12 Pro…");
                if(!filza)await owner.ReadyPhotos(id);await Task.Run(()=>{if(filza)CopyUSB(id,path);else Upload(id,path);});
                Say(filza?"Filza: /var/mobile/Media/Downloads/iBridge":"Fotky potvrdili import.");
            }catch(Exception e){Say(e.Message+(filza?"":" Otvor iBridge Photos alebo použi Filzu."));}
        }
        void NewJob(){tasks.ClearSelected();LoadJob(new Job{Name="Úloha "+(data.Jobs.Count+1),Due=DateTime.Now.AddMinutes(10).Ticks});}
        void LoadJob(Job j){
            container.Text=j.Container;name.Text=j.Name;profile.Text=j.Profile;caption.Text=j.Caption;mode.SelectedItem=j.Mode;count.Value=j.Scrolls;
            daily.Checked=j.Daily;due.Value=new DateTime(j.Due);prompt.Text=j.Prompt;
            media.ClearSelected();if(data.Media.Contains(j.Media))media.SelectedItem=j.Media;
        }
        Job Editor(){var d=due.Value;return new Job{Container=container.Text.Trim(),Name=name.Text.Trim(),Profile=profile.Text.Trim().TrimStart('@'),Media=media.SelectedItem as string??"",Caption=caption.Text,Mode=(string)mode.SelectedItem,Prompt=prompt.Text,Scrolls=(int)count.Value,Daily=daily.Checked,Due=new DateTime(d.Year,d.Month,d.Day,d.Hour,d.Minute,0).Ticks};}
        void RefreshPlans(){
            loading=true;var sel=tasks.SelectedItems.Cast<Job>().ToArray();tasks.Items.Clear();
            foreach(var job in data.Jobs){int i=tasks.Items.Add(job);if(sel.Contains(job))tasks.SetSelected(i,true);}loading=false;
        }
        async Task<Job> Prepare(){
            Job j=Editor();
            if(j.Name.Length==0)throw new IOException("Zadaj názov.");
            if(j.Mode==modes[3]&&!File.Exists(j.Media))throw new IOException("Vyber súbor pre Reel.");
            if((j.Mode==modes[3]||j.Mode==modes[2])&&!Regex.IsMatch(j.Profile,@"^[a-zA-Z0-9._]{1,30}$"))throw new IOException("Zadaj presný profil.");
            if(j.Media!="")j.Hash=await Task.Run(()=>Digest(j.Media));
            return j;
        }
        async void SaveJob(){try{
            var old=tasks.SelectedItems.Count==1?(Job)tasks.SelectedItem:null;
            if(tasks.SelectedItems.Count>1||Busy(old))throw new IOException("Vyber jednu neaktívnu úlohu alebo klikni Nová úloha.");
            var j=await Prepare();
            if(old==null)data.Jobs.Add(j);else data.Jobs[data.Jobs.IndexOf(old)]=j;
            Persist();RefreshPlans();tasks.ClearSelected();tasks.SelectedItem=j;Say("Pripnuté. Na automatický štart klikni Naplánovať.");
        }catch(Exception e){Say(e.Message);}}
        void Arm(){
            var selected=tasks.SelectedItems.Cast<Job>().ToArray();
            if(selected.Length==0||selected.Any(j=>Busy(j)||j.Due<=DateTime.Now.Ticks))throw new IOException("Vyber uložený plán s budúcim časom.");
            foreach(var j in selected){j.Armed=true;j.State="Naplánované";}
            Persist();RefreshPlans();Say("Čas spustenia nastavený podľa hodín Windows.");
        }
        void Disarm(){foreach(Job j in tasks.SelectedItems){j.Armed=false;if(!Busy(j))j.State="Uložené";}Persist();RefreshPlans();}
        void RemoveTask(){if(tasks.SelectedItems.Count!=1||Busy((Job)tasks.SelectedItem))return;
            if(MessageBox.Show("Odstrániť tento plán zo zoznamu?","iBridge",MessageBoxButtons.YesNo)==DialogResult.Yes){data.Jobs.Remove((Job)tasks.SelectedItem);Persist();RefreshPlans();NewJob();}}
    }
}