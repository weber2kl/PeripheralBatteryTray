using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class Tray : ApplicationContext {
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PeripheralBatteryTray");
    static readonly string Bin=AppDomain.CurrentDomain.BaseDirectory;
    readonly NotifyIcon[] icons={new NotifyIcon(),new NotifyIcon()};
    readonly ContextMenuStrip[] menus={new ContextMenuStrip(),new ContextMenuStrip()};
    readonly string[] selected={"AJAZZ","Logitech G435"};
    readonly string[] defaults={"AJAZZ","Logitech G435"};
    readonly Dictionary<string,string> deviceNames=new Dictionary<string,string>();
    readonly Dictionary<string,string> last=new Dictionary<string,string>();
    readonly Dictionary<string,DateTime> times=new Dictionary<string,DateTime>();
    readonly List<Process> workers=new List<Process>();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    readonly DeviceReading[] readings=new DeviceReading[2];
    DeviceFlyout flyout;
    readonly TaskbarWidget widget;
    readonly System.Windows.Forms.Timer position=new System.Windows.Forms.Timer();
    readonly Control dispatch=new Control();
    readonly NotifyIcon alertIcon=new NotifyIcon();
    readonly System.Windows.Forms.Timer alertTimeout=new System.Windows.Forms.Timer{Interval=15000};
    bool busy,closing,selectionChanged;
    DateTime nextHeadset=DateTime.MinValue;
    
    [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32")] static extern bool SetProcessDPIAware();

    [STAThread] static int Main(string[] args) {
        if(args.Length>0 && args[0].StartsWith("--read-")) {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
            try {
                if(args[0]=="--read-bluetooth") Console.WriteLine(Bluetooth.Scan());
                else if(args[0]=="--read-mouse") Console.WriteLine(Hid.Mouse());
                else if(args[0]=="--read-headset" || args[0]=="--read-headset-feature") {
                    bool acquired; using(var gate=new Mutex(true,@"Local\PeripheralBatteryTray-G435",out acquired)) {
                        if(!acquired || !Audio.Idle()) Console.WriteLine("Нет свежих данных|G435 занят");
                        else Console.WriteLine(args[0]=="--read-headset"?Hid.Realtek(true):Hid.Headset(true));
                    }
                }
                else if(args[0]=="--read-idle") Console.WriteLine(Audio.Idle()?"idle":"busy");
                else Console.WriteLine(Hid.Headset(false));
                return 0;
            } catch(Exception ex) {Console.WriteLine("Нет данных|"+ex.Message);return 1;}
        }
        bool first;
        using(var mutex=new Mutex(true,@"Local\PeripheralBatteryTray-v1",out first)) {
            if(!first) return 0;
            SetProcessDPIAware(); Application.EnableVisualStyles();
            using(var app=new Tray()) Application.Run(app);
        }
        return 0;
    }
    Tray() {
        Directory.CreateDirectory(Folder);
        alertIcon.Icon=SystemIcons.Information;alertIcon.Text="PeripheralBatteryTray";
        alertTimeout.Tick+=(s,e)=>{alertTimeout.Stop();alertIcon.Visible=false;};
        widget=new TaskbarWidget(menus); widget.OpenDetails+=delegate(Rectangle anchor){
            // Explorer finishes activating its taskbar after the child receives mouse-up.
            var settle=new System.Windows.Forms.Timer{Interval=100};
            settle.Tick+=(sender,e)=>{settle.Dispose();if(!closing)ToggleDetails(anchor);};
            settle.Start();
        };
        for(int i=0;i<2;i++) {
            try { string s=File.ReadAllText(Path.Combine(Folder,"choice"+i)).Trim(); if(s.Length>0) selected[i]=s; } catch(IOException) {}
            menus[i].Opening+=(sender,e)=>{
                var item=((ContextMenuStrip)sender).Items["startup"] as ToolStripMenuItem;
                if(item!=null)item.Checked=Preferences.StartsWithWindows();
            };
            RestoreReading(i);
            icons[i].ContextMenuStrip=menus[i]; icons[i].MouseClick+=(sender,e)=>{if(e.Button==MouseButtons.Left)ToggleDetails(new Rectangle(Cursor.Position,Size.Empty));};
            Update(i,"Нет данных|Ожидание первого ответа");
            Menu(i,new string[0]);
        }
        IntPtr handle=dispatch.Handle;
        PositionWidget(); position.Interval=1500; position.Tick+=(s,e)=>PositionWidget(); position.Start();
        timer.Interval=60000; timer.Tick+=(s,e)=>Poll(false); timer.Start();
        dispatch.BeginInvoke((Action)(()=>Poll(false)));
    }
    void RestoreReading(int i) {
        try {
            string[] row=File.ReadAllLines(Path.Combine(Folder,"last"+i+".txt"));
            DateTime when;
            if(row.Length==4 && row[0]==selected[i] && row[2].Contains("%") && DateTime.TryParse(row[3],null,System.Globalization.DateTimeStyles.RoundtripKind,out when)) {
                string key=i+" "+selected[i];last[key]=row[2];deviceNames[key]=row[1];times[key]=when;
            }
        } catch(IOException) {}
    }
    void ToggleDetails(Rectangle anchor){if(flyout==null)flyout=new DeviceFlyout(readings,()=>Poll(true),()=>busy);flyout.Toggle(anchor);}
    void PositionWidget(){bool fallback=!widget.Attach(); foreach(var icon in icons) icon.Visible=fallback;}
    void Menu(int i,IEnumerable<string> names) {
        var m=menus[i];
        if(m.Visible) return;
        while(m.Items.Count>0) m.Items[0].Dispose();
        m.Items.Add("Обновить сейчас",null,(s,e)=>Poll(true));
        var list=new ToolStripMenuItem(i==0?"Выбор мыши":"Выбор наушников");
        foreach(string name in new[]{defaults[i],selected[i]}.Concat(names).Distinct()) {
            string n=name;
            var item=new ToolStripMenuItem(n,null,(s,e)=>{
                selected[i]=n; selectionChanged=busy;
                try {File.WriteAllText(Path.Combine(Folder,"choice"+i),n);} catch(IOException) {}
                Update(i,"Нет данных|Ожидание опроса");
                Poll(true);
            });
            item.Checked=n==selected[i]; list.DropDownItems.Add(item);
        }
        m.Items.Add(list);
        m.Items.Add("Диагностика",null,(s,e)=>{
            string path=Path.Combine(Folder,"status.txt");
            if(File.Exists(path)) Process.Start("notepad.exe","\""+path+"\"");
        });
        var startup=new ToolStripMenuItem("Запускать при входе в Windows"){Checked=Preferences.StartsWithWindows()};
        startup.Click+=(s,e)=>{
            try {Preferences.SetStartup(!Preferences.StartsWithWindows());startup.Checked=Preferences.StartsWithWindows();}
            catch(Exception ex){MessageBox.Show(ex.Message,"Автозапуск");}
        };
        startup.Name="startup";
        m.Items.Add(startup);
        m.Items.Add("Выход",null,(s,e)=>ExitThread());
    }
    async Task<string> Run(string exe,string args,int timeout) {
        if(closing) return "Нет данных|Приложение завершает работу";
        var start=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8, WorkingDirectory=Bin};
        using(var p=new Process{StartInfo=start}) {
            p.Start(); workers.Add(p);
            try {
                var output=p.StandardOutput.ReadToEndAsync();
                bool done=await Task.Run(()=>p.WaitForExit(timeout));
                if(!done) {if(!p.HasExited)p.Kill(); return "Нет свежих данных|Тайм-аут";}
                string value=(await output).Trim();
                return value.Length>0?value:"Нет данных|Источник не вернул показаний";
            } finally {workers.Remove(p);}
        }
    }
    async Task<string> Head(bool manual) {
        string exe=Application.ExecutablePath;
        if(!manual && DateTime.UtcNow<nextHeadset) {
            string state=await Run(exe,"--read-presence",4000);
            if(state.StartsWith("Отключено")) {nextHeadset=DateTime.MinValue; return state;}
            return "Нет свежих данных|Следующее чтение G435 через "+Math.Ceiling((nextHeadset-DateTime.UtcNow).TotalMinutes)+" мин";
        }
        string presence=await Run(exe,"--read-presence",4000);
        if(!presence.Contains("Приёмник подключён")) return presence;
        if(await Run(exe,"--read-idle",4000)!="idle"){nextHeadset=DateTime.MinValue;return "Нет свежих данных|Аудиосеанс активен или его состояние неизвестно";}
        string headset=await Run(exe,"--read-headset",18000);
        if(headset.StartsWith("≈")) nextHeadset=DateTime.UtcNow.AddMinutes(15);
        return headset;
    }
    async void Poll(bool manual) {
        if(busy || closing) return;
        busy=true;
        if(flyout!=null && flyout.Visible)flyout.RefreshRows();
        try {
            var mouse=selected[0]==defaults[0]?Run(Application.ExecutablePath,"--read-mouse",5000):Task.FromResult("");
            var head=selected[1]==defaults[1]?Head(manual):Task.FromResult("");
            var bt=Run(Application.ExecutablePath,"--read-bluetooth",5000);
            await Task.WhenAll(mouse,head);
            if(closing) return;
            var hardware=new[]{mouse.Result,head.Result};
            var lines=new string[2];
            for(int i=0;i<2;i++) if(selected[i]==defaults[i]) lines[i]=Update(i,hardware[i]);
            string entries=await bt;
            if(closing) return;
            for(int i=0;i<2;i++) {
                var available=new Dictionary<string,string>();
                foreach(string line in entries.Split('\n')) {
                    string[] a=line.Trim().Split('|');
                    if(a.Length==3 && a[0]==(i==0?"M":"H")) available[a[1]]=a[2];
                }
                if(selected[i]!=defaults[i]) {
                    string v;
                    if(!available.TryGetValue(selected[i],out v)) v="Нет данных";
                    lines[i]=Update(i,v+"|Bluetooth · свойства Windows");
                }
                Menu(i,available.Keys);
            }
            File.WriteAllLines(Path.Combine(Folder,"status.txt"),new[]{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"),lines[0],lines[1]},Encoding.UTF8);
        } catch(Exception e) {
            if(!closing) for(int i=0;i<2;i++) Update(i,"Нет данных|"+e.Message);
        } finally {busy=false; if(!closing && flyout!=null && flyout.Visible)flyout.RefreshRows(); if(selectionChanged && !closing) {selectionChanged=false; Poll(true);}}
    }
    string Update(int i,string result) {
        string[] a=result.Split('|');
        string key=i+" "+selected[i], name=a.Length==3?a[1]:selected[i];
        string status=a[0],detail=a.Length>1?a[a.Length-1]:"";
        bool tier=status=="Низкий" || status=="Средний" || status=="Высокий";
        bool fresh=status.Contains("%") || tier;
        if(a.Length==3) deviceNames[key]=name; else if(deviceNames.ContainsKey(key)) name=deviceNames[key];
        if(fresh) {last[key]=status; times[key]=DateTime.Now; if(widget!=null)try {File.WriteAllLines(Path.Combine(Folder,"last"+i+".txt"),new[]{selected[i],name,status,times[key].ToString("o")},Encoding.UTF8);} catch(IOException) {}}
        int percent; int? level=null;
        if(fresh && int.TryParse(status.Split('%')[0].TrimStart('≈'),out percent)) level=percent;
        if(tier) level=status=="Низкий"?25:status=="Средний"?50:100;
        string full=status;
        if(!fresh && last.ContainsKey(key)) {
            string old="Последнее показание "+last[key]+" "+times[key].ToString("HH:mm");
            full=status=="Отключено"?status+" · "+old:old;
        }
        if(readings!=null){
            string transport=selected[i]!=defaults[i]?"Bluetooth":i==1?"USB · LIGHTSPEED":detail.Contains("2,4")?"USB · 2,4 ГГц":detail.Contains("HID USB")?"USB · кабель":"AJAZZ HID";
            string previous;DateTime stamp;last.TryGetValue(key,out previous);times.TryGetValue(key,out stamp);
            readings[i]=DeviceReading.From(name,status,detail,transport,previous,stamp);
            if(Preferences.RecordLevel(key,readings[i])){
                alertIcon.Visible=true;
                alertIcon.ShowBalloonTip(8000,"Низкий заряд",name+" · "+readings[i].Percent.Value+"%",ToolTipIcon.Warning);
                alertTimeout.Stop();alertTimeout.Start();
            }
            if(flyout!=null && flyout.Visible)flyout.RefreshRows();
        }
        Display(i,name,full,detail,level);
        return name+" — "+full+" — "+detail+(fresh?" · "+times[key].ToString("HH:mm:ss"):"");
    }
    void Display(int i,string name,string status,string detail,int? pct) {
        if(widget!=null)widget.Reading(i,name,status);
        if(name.Length+status.Length>60 && name.Length>12) name=name.Substring(0,12)+"…";
        string title=name+" · "+status;
        icons[i].Text=title.Substring(0,Math.Min(63,title.Length));
        Icon old=icons[i].Icon;
        icons[i].Icon=Draw(i,pct);
        if(old!=null) old.Dispose();
    }
    internal static Icon Draw(int i,int? pct) {
        using(var b=new Bitmap(32,32)) using(var g=Graphics.FromImage(b)) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            TaskbarWidget.Glyph(g,i,new Rectangle(0,0,32,32),SystemColors.WindowText,SystemColors.Window);
            IntPtr h=b.GetHicon();try {using(var temp=Icon.FromHandle(h))return (Icon)temp.Clone();}finally {DestroyIcon(h);}
        }
    }
    protected override void ExitThreadCore() {
        closing=true; alertTimeout.Dispose();alertIcon.Dispose();timer.Stop(); position.Stop();if(flyout!=null)flyout.Dispose();widget.Dispose();position.Dispose();
        foreach(var p in workers.ToArray()) try {
            // Let a short G435 transaction restore the audio bridge before exiting.
            if(!p.HasExited && !p.WaitForExit(18000)) p.Kill();
        } catch(InvalidOperationException) {}
        foreach(var icon in icons){icon.Visible=false;var old=icon.Icon;icon.Dispose();if(old!=null)old.Dispose();}
        foreach(var menu in menus)menu.Dispose();
        timer.Dispose(); dispatch.Dispose(); base.ExitThreadCore();
    }
}






