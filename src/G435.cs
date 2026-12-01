using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal static partial class Hid {
    [DllImport("hidapi")] static extern int hid_write(IntPtr h,byte[] data,UIntPtr length);
    [DllImport("hidapi")] static extern int hid_read_timeout(IntPtr h,[Out]byte[] data,UIntPtr length,int timeout);
    static bool Bridge(IntPtr h,byte op,params byte[] body) {
        var packet=new byte[515]; packet[0]=6; packet[1]=op; packet[2]=3;
        Array.Copy(body,0,packet,3,body.Length);
        if(hid_write(h,packet,(UIntPtr)515)!=515)return false;
        var clock=Stopwatch.StartNew(); var ack=new byte[64];
        while(clock.ElapsedMilliseconds<800) {
            int n=hid_read_timeout(h,ack,(UIntPtr)64,80);
            if(n<0) break;
            if(n>=2 && ack[0]==6) return ack[1]==0x5a || ack[1]==0xfe;
        }
        return false;
    }
    static int Query(IntPtr h,byte category,byte seq,byte len,params byte[] command) {
        var body=new byte[7+command.Length];
        body[0]=(byte)(5+command.Length); body[2]=80;body[3]=65;
        body[4]=category;body[5]=seq;body[6]=len; Array.Copy(command,0,body,7,command.Length);
        if(!Bridge(h,4,body))return -1;
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<1100) {
            byte[] b=Feature(h);
            for(int i=0;i+3<b.Length;i++) {
                if(category==14 && b[i]==2 && b[i+1]==0 && b[i+2]==command[0])return b[i+3];
                if(category==6 && i+6<b.Length && b[i]==7 && b[i+1]==0 && b[i+2]==6 && b[i+3]==(seq|128) && b[i+4]==0)
                    return b[i+5]+256*b[i+6];
            }
            Thread.Sleep(30);
        }
        return -1;
    }
    public static string Realtek(bool probe) {
        return Read(0x046d,0x0acb,i=>i.page==0xffc0,h=>{
            if(!probe)return "Нет данных|Приёмник подключён";
            try {
                if(!Bridge(h,1))return "Нет свежих данных|Приёмник не подтвердил начало чтения";
                for(int i=0;i<16;i++){var b=Feature(h);if(b.Length<2 || b[1]==255)break;}
                int connected=Query(h,14,1,1,0xe3);
                if(connected==0)return "Отключено|G435 · приёмник ответил, радиосвязь отсутствует";

                int mv=Query(h,6,2,1,0,49);
                if(mv<3000 || mv>4300) {
                    try {
                        Query(h,14,3,2,0xe1,1);
                        mv=Query(h,6,4,1,0,49);
                    } finally {Query(h,14,5,2,0xe1,0);}
                }
                return mv>=3000 && mv<=4300?"≈"+Percent(mv)+"%|Logitech G435|LIGHTSPEED HID · "+mv+" мВ":"Нет свежих данных|G435 · достоверное напряжение не получено";
            } finally {if(!Bridge(h,8) && !Bridge(h,8))throw new Exception("G435 · проверьте возврат приёмника в аудиорежим");}
        });
    }
}

