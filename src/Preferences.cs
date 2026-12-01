using System;
using Microsoft.Win32;
using System.Windows.Forms;

internal static class Preferences {
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string StartName="PeripheralBatteryTray";
    public static bool StartsWithWindows(){
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey))
            return key!=null && String.Equals(key.GetValue(StartName) as string,Command,StringComparison.OrdinalIgnoreCase);
    }
    static string Command { get{return "\""+Application.ExecutablePath+"\"";} }
    public static void SetStartup(bool enabled){
        using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
            if(enabled)key.SetValue(StartName,Command);else key.DeleteValue(StartName,false);
        }
    }
    public static bool ShouldAlert(int? level,bool stale,bool alreadyLow){
        return level.HasValue && level.Value<=15 && !stale && !alreadyLow;
    }
    public static bool RecordLevel(string device,DeviceReading reading){
        if(reading.Stale || !reading.Percent.HasValue)return false;
        using(var key=Registry.CurrentUser.CreateSubKey(@"Software\PeripheralBatteryTray\BatteryAlerts")){
            bool wasLow=Object.Equals(key.GetValue(device),1),low=reading.Percent.Value<=15;
            if(low!=wasLow)key.SetValue(device,low?1:0,RegistryValueKind.DWord);
            return ShouldAlert(reading.Percent,false,wasLow);
        }
    }
}
