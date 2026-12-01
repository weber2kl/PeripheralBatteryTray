using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

internal class Checks {
    static void Require(bool ok,string label) {
        if(!ok) throw new Exception(label);
        Console.WriteLine("OK "+label);
    }
    [STAThread] static int Main(string[] args) {
        // Keep synthetic readings out of the user's process and status file.
        var tray=(Tray)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Tray));
        const BindingFlags fields=BindingFlags.NonPublic|BindingFlags.Instance;
        foreach(var name in new[]{"last","times","deviceNames","workers"}) {
            var f=typeof(Tray).GetField(name,fields);
            f.SetValue(tray,Activator.CreateInstance(f.FieldType));
        }
        typeof(Tray).GetField("selected",fields).SetValue(tray,new[]{"Тестовая мышь","Тестовая гарнитура"});
        var icons=new[]{new NotifyIcon(),new NotifyIcon()};
        typeof(Tray).GetField("icons",fields).SetValue(tray,icons);
        var update=typeof(Tray).GetMethod("Update",fields);
        Func<string,string> simulate=s=>(string)update.Invoke(tray,new object[]{0,s+"|Тест"});
        Require(simulate("Нет данных").Contains("Нет данных"),"unknown");
        Require(simulate("0%").Contains("0%"),"empty battery");
        Require(simulate("100% · Заряжается").Contains("Заряжается"),"full / charging");
        Require(simulate("Нет свежих данных").Contains("Последнее показание 100%"),"stale");
        Require(simulate("Отключено").Contains("Отключено"),"disconnect");
        Require(simulate("Средний").Contains("Средний"),"tier");
        Require(!icons[0].Text.Contains("%"),"tier tooltip");
        using(var grid=new Bitmap(240,66)) using(var g=Graphics.FromImage(grid)) {
            for(int row=0;row<2;row++) {
                g.FillRectangle(row==0?Brushes.WhiteSmoke:Brushes.Black,0,33*row,240,33);
                for(int col=0;col<8;col++) using(var icon=Tray.Draw(col/4,new int?[]{null,0,50,100}[col%4]))
                    g.DrawIcon(icon,new Rectangle(4+30*col,6+row*33,20,20));
            }
            if(args.Length>0) grid.Save(args[0]);
        }
        foreach(int pct in new[]{0,4,15,16,84,100}) {
            var sample=DeviceReading.From("Mouse",pct+"%","HID","USB",null,DateTime.Now);
            Require(sample.Percent==pct && sample.Low==(pct<=15),"fresh "+pct+"%");
        }
        var missing=DeviceReading.From("Headset","Заряд недоступен","","Bluetooth",null,DateTime.Now);
        Require(missing.Value=="—" && missing.State=="Подключено" && missing.Caption=="Заряд недоступен","connected without battery");
        var saved=DeviceReading.From("G435","Отключено","","USB","≈4%",DateTime.Now);
        Require(saved.Percent==4 && saved.Stale && !saved.Low && saved.State=="Отключено","offline cached estimate");
        Require(DeviceReading.From("Mouse","20% · Заряжается","","USB",null,DateTime.Now).Caption=="Заряжается","confirmed charge flag");
        Require(Preferences.ShouldAlert(15,false,false),"fresh low threshold");
        Require(!Preferences.ShouldAlert(4,true,false) && !Preferences.ShouldAlert(null,false,false),"ignore stale and missing");
        Require(!Preferences.ShouldAlert(4,false,true) && !Preferences.ShouldAlert(16,false,false),"no repeated low alert");
        SynchronizationContextReset();
        var run=typeof(Tray).GetMethod("Run",fields);
        var task=(Task<string>)run.Invoke(tray,new object[]{Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile -Command Start-Sleep -Seconds 5",150});
        Require(task.GetAwaiter().GetResult().Contains("Тайм-аут"),"worker timeout");
        foreach(var icon in icons){if(icon.Icon!=null)icon.Icon.Dispose();icon.Dispose();}
        return 0;
    }
    static void SynchronizationContextReset(){System.Threading.SynchronizationContext.SetSynchronizationContext(null);}
}
