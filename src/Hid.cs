using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static partial class Hid {
    [StructLayout(LayoutKind.Sequential)]
    struct Info {
        public IntPtr path;
        public ushort vid,pid;
        public IntPtr serial;
        public ushort release;
        public IntPtr maker,product;
        public ushort page,usage;
        public int iface;
        public IntPtr next;
        public int bus;
    }
    [DllImport("hidapi")] static extern IntPtr hid_enumerate(ushort vid,ushort pid);
    [DllImport("hidapi")] static extern void hid_free_enumeration(IntPtr list);
    [DllImport("hidapi")] static extern IntPtr hid_open_path(IntPtr path);
    [DllImport("hidapi")] static extern void hid_close(IntPtr handle);
    [DllImport("hidapi")] static extern int hid_send_feature_report(IntPtr handle,byte[] data,UIntPtr length);
    [DllImport("hidapi")] static extern int hid_get_feature_report(IntPtr handle,[In,Out]byte[] data,UIntPtr length);

    static string Read(ushort vid,ushort pid, Predicate<Info> accept,Func<IntPtr,string> read) {
        IntPtr list=hid_enumerate(vid,pid);
        try {
            for(IntPtr p=list;p!=IntPtr.Zero;) {
                Info i=(Info)Marshal.PtrToStructure(p,typeof(Info));
                p=i.next;
                if(!accept(i)) continue;
                IntPtr h=hid_open_path(i.path);
                if(h==IntPtr.Zero) return "Нет данных|HID занят или недоступен";
                try {return read(h);} finally {hid_close(h);}
            }
            return "Отключено|Приёмник отсутствует";
        } finally {hid_free_enumeration(list);}
    }
    public static string Mouse() {
        string wireless=MousePort(0x5b2f);
        if(wireless.Contains("%")) return wireless;
        string cable=MousePort(0x5b2e);
        return cable.StartsWith("Отключено") ? wireless : cable;
    }
    static string MousePort(ushort pid) {
        return Read(0x248a,pid,i=>i.page==0xff00 && i.usage==1,h=>{
            for(int attempt=0;attempt<3;attempt++) {
                byte[] q=new byte[33];
                q[0]=12; q[1]=1; q[2]=32; q[4]=(byte)(Environment.TickCount+attempt);
                if(hid_send_feature_report(h,q,(UIntPtr)33)!=33) return "Нет данных|Запрос состояния HID отклонён";
                Thread.Sleep(40);
                byte[] r=new byte[33]; r[0]=12;
                if(hid_get_feature_report(h,r,(UIntPtr)33)!=33 || r[0]!=12 || r[1]!=1 || r[2]!=32 || r[4]!=q[4] || r[6]==0 || r[18]>100 || r[19]>2) continue;
                string tag=Encoding.ASCII.GetString(r,8,4);
                string model=tag=="M139"?"AJ139 Pro":tag=="M184"?"AJ179":tag=="M620"?"AJ159 / AJ159 MC":null;
                if(model==null) return "Нет данных|Неизвестная модель приёмника AJAZZ";
                return r[18]+"%"+(r[19]==1?" · Заряжается":"")+"|AJAZZ "+model+"|HID "+(pid==0x5b2f?"2,4 ГГц":"USB")+" · "+tag+" · ответ 0C/20";
            }
            return "Нет свежих данных|Нет подтверждённого ответа мыши";
        });
    }
    static bool Send(IntPtr h,params byte[] bytes) {
        byte[] b=new byte[64]; Array.Copy(bytes,b,bytes.Length);
        return hid_send_feature_report(h,b,(UIntPtr)64)==64;
    }
    static byte[] Feature(IntPtr h) {
        byte[] b=new byte[64]; b[0]=6;
        int n=hid_get_feature_report(h,b,(UIntPtr)64);
        Array.Resize(ref b,Math.Max(n,0));
        return b;
    }
    static int Percent(int mv) {
        int[] voltage={3300,3500,3600,3650,3700,3750,3800,3900,4000,4100,4200};
        int[] percent={0,5,10,20,30,40,50,65,80,90,100};
        for(int i=1;i<voltage.Length;i++)
            if(mv<=voltage[i]) return Math.Max(0,(int)Math.Round(percent[i-1]+(mv-voltage[i-1])*(double)(percent[i]-percent[i-1])/(voltage[i]-voltage[i-1])));
        return 100;
    }
    public static string Headset(bool probe) {
        return Read(0x046d,0x0acb,i=>i.page==0xffc0,h=>{
            if(!probe) return "Нет данных|Приёмник подключён";
            if(!Send(h,6,1,3)) return "Нет данных|Приёмник отклонил запрос";
            try {
                Thread.Sleep(250); Feature(h);
                try {
                    if(!Send(h,6,4,3,0,7,80,65,14,0,2,225,1)) return "Нет данных|Канал гарнитуры недоступен";
                    Thread.Sleep(120);
                    if(!Send(h,6,4,3,0,7,80,65,6,0,1,0,49)) return "Нет данных|Запрос батареи отклонён";
                    var watch=Stopwatch.StartNew();
                    while(watch.ElapsedMilliseconds<1000) {
                        byte[] b=Feature(h);
                        for(int i=0;i+4<b.Length;i++) {
                            if(b[i]!=6 || b[i+1]!=128 || b[i+2]!=0) continue;
                            int mv=b[i+3]+256*b[i+4];
                            if(mv>=3000 && mv<=4300) return "≈"+Percent(mv)+"%|Logitech G435|HID LIGHTSPEED · "+mv+" мВ";
                        }
                        Thread.Sleep(50);
                    }
                    return "Нет свежих данных|Приёмник доступен, гарнитура не ответила";
                } finally {Send(h,6,4,3,0,7,80,65,14,0,2,225,0);}
            } finally {if(!Send(h,6,8,3) && !Send(h,6,8,3)) throw new Exception("Не удалось вернуть приёмник в аудиорежим");}
        });
    }
}




