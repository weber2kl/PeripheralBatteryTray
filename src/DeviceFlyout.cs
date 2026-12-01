using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class DeviceReading {
    public string Name, Transport, State, Caption, Value;
    public int? Percent;
    public bool Stale, WaitingForAudio;
    public bool Low {get{return !Stale && Percent.HasValue && Percent<=15;}}
    public static DeviceReading From(string name,string status,string detail,string transport,string saved,DateTime when) {
        var r=new DeviceReading{Name=name,Transport=transport};
        bool live=status.Contains("%"), cached=!live && saved!=null && saved.Contains("%");
        r.Value=live?status.Split(' ')[0]:cached?saved.Split(' ')[0]:"—";
        int n;
        if(int.TryParse(r.Value.Trim('≈','%'),out n) && n>=0 && n<=100)r.Percent=n;
        r.Stale=cached;
        r.State=status=="Отключено"?"Отключено":live || status=="Заряд недоступен"?"Подключено":
            detail.Contains("Аудиосеанс")?"Приёмник подключён":detail.Contains("Следующее чтение")?"Приёмник подключён":"Связь не подтверждена";
        r.Caption=cached?"Последнее показание · "+when.ToString(when.Date==DateTime.Today?"'сегодня в' HH:mm":"dd.MM HH:mm"):
            !live?"Заряд недоступен":status.Contains("Заряжается")?"Заряжается":r.Low?"Низкий заряд":"Обновлено в "+when.ToString("HH:mm");
        if(r.Value.StartsWith("≈"))r.Caption=cached?"Оценка · последнее чтение "+when.ToString(when.Date==DateTime.Today?"'сегодня в' HH:mm":"dd.MM HH:mm"):"Оценка по напряжению · "+when.ToString("HH:mm");
        r.WaitingForAudio=detail.Contains("Аудиосеанс") || detail.Contains("G435 занят");return r;
    }
}

internal sealed class DeviceFlyout : Form {
    readonly DeviceReading[] rows;
    readonly Panel list=new Panel();
    readonly Action refresh;
    readonly Func<bool> polling;
    Rectangle anchor;
    readonly Timer dismissal=new Timer{Interval=35};
    [System.Runtime.InteropServices.DllImport("user32")]static extern short GetAsyncKeyState(int key);
    readonly ToolTip hints=new ToolTip();
    public DeviceFlyout(DeviceReading[] readings,Action refresh,Func<bool> polling) {
        this.refresh=refresh;this.polling=polling;rows=readings; Text="Заряд устройств";FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;TopMost=true;
        list.Dock=DockStyle.Fill;list.AutoScroll=true;Controls.Add(list);
        Deactivate+=(sender,e)=>{if(!anchor.Contains(Cursor.Position))Hide();};
        dismissal.Tick+=(sender,e)=>{
            if((GetAsyncKeyState(27)&0x8000)!=0){Hide();return;}
            Point pointer=Cursor.Position;
            if(Control.MouseButtons!=MouseButtons.None && !Bounds.Contains(pointer) && !anchor.Contains(pointer))Hide();
        };
        VisibleChanged+=(sender,e)=>dismissal.Enabled=Visible;
    }
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x80;p.ClassStyle|=0x20000;return p;}}
    protected override bool ProcessCmdKey(ref Message msg,Keys key){if(key==Keys.Escape){Hide();return true;}return base.ProcessCmdKey(ref msg,key);}
    public void Toggle(Rectangle bounds){
        if(Visible){Hide();return;}

        anchor=bounds;RefreshRows();Show();Activate();
    }
    static Label LabelAt(Control host,string text,Font font,Color fg,int x,int y,int w,int h){
        var l=new Label{Text=text,Font=font,ForeColor=fg,Location=new Point(x,y),Size=new Size(w,h),UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        host.Controls.Add(l);return l;
    }
    readonly Font heading=new Font("Segoe UI Semibold",14),model=new Font("Segoe UI Semibold",10),small=new Font("Segoe UI",9),number=new Font("Segoe UI Semibold",13);
    public void RefreshRows(){
        Rectangle area=Screen.FromRectangle(anchor).WorkingArea;
        float scale;using(var g=CreateGraphics())scale=g.DpiX/96f;
        Func<int,int> u=v=>(int)Math.Round(scale*v);
        bool light=Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==1;
        Color bg=light?Color.FromArgb(250,250,252):Color.FromArgb(35,36,40);
        Color fg=light?Color.FromArgb(30,32,38):Color.WhiteSmoke,sub=light?Color.FromArgb(83,90,100):Color.Silver;
        Color track=light?Color.FromArgb(224,228,233):Color.FromArgb(67,70,77);
        int w=Math.Min(u(350),area.Width), pad=u(16),y=u(54);
        list.SuspendLayout();
        hints.RemoveAll();while(list.Controls.Count>0)list.Controls[0].Dispose();
        BackColor=list.BackColor=bg;LabelAt(list,"Заряд устройств",heading,fg,pad,u(7),w-2*pad,u(34));
        var button=new Button{Text="↻",AccessibleName="Обновить заряд",Font=number,FlatStyle=FlatStyle.Flat,ForeColor=fg,Size=new Size(u(32),u(30)),Location=new Point(w-pad-u(32),u(10)),Enabled=!polling()};
        button.FlatAppearance.BorderSize=0;button.Click+=(s,e)=>refresh();hints.SetToolTip(button,"Обновить сейчас");list.Controls.Add(button);button.BringToFront();
        for(int i=0;i<rows.Length;i++){
            DeviceReading r=rows[i];if(r==null)continue;
            int x=u(58), valueWidth=u(62), textWidth=w-x-pad-valueWidth-u(4);
            int nameHeight=Math.Max(u(23),TextRenderer.MeasureText(r.Name,model,new Size(textWidth,10000),TextFormatFlags.WordBreak|TextFormatFlags.NoPadding).Height+u(4));
            var name=LabelAt(list,r.Name,model,fg,x,y,textWidth,nameHeight);hints.SetToolTip(name,r.Name);
            Color accent=r.Low?(light?Color.DarkRed:Color.Salmon):light?Color.FromArgb(0,112,125):Color.FromArgb(96,201,200);
            var icon=new Panel{Location=new Point(pad,y+u(2)),Size=new Size(u(30),u(32))};int kind=i;
            icon.Paint+=(s,e)=>TaskbarWidget.Glyph(e.Graphics,kind,new Rectangle(u(3),u(2),u(24),u(26)),fg,bg);list.Controls.Add(icon);
            var value=LabelAt(list,r.Value.TrimStart('≈'),number,r.Low?accent:fg,w-pad-valueWidth,y,valueWidth,u(27));value.TextAlign=ContentAlignment.MiddleRight;
            y+=nameHeight;LabelAt(list,r.Transport+" · "+r.State,small,sub,x,y,w-x-pad,u(22));y+=u(29);
            var bar=new Panel{Location=new Point(x,y),Size=new Size(w-x-pad,u(4)),BackColor=track};
            if(r.Percent.GetValueOrDefault()>0)bar.Controls.Add(new Panel{Dock=DockStyle.Left,Width=bar.Width*r.Percent.Value/100,BackColor=r.Stale?sub:accent});
            list.Controls.Add(bar);y+=u(9);LabelAt(list,r.Caption,small,sub,x,y,w-x-pad,u(22));y+=u(34);
            if(r.WaitingForAudio){LabelAt(list,"Обновим после паузы в звуке",small,sub,x,y-u(12),w-x-pad,u(22));y+=u(16);}
            if(i==0){list.Controls.Add(new Panel{Location=new Point(pad,y),Size=new Size(w-2*pad,1),BackColor=track});y+=u(13);}
        }
        list.ResumeLayout();ClientSize=new Size(w,Math.Min(y,area.Height));
        int top=anchor.Top-Height-u(6);if(top<area.Top)top=anchor.Bottom+u(6);
        Location=new Point(Math.Max(area.Left,Math.Min(area.Right-Width,anchor.Right-Width)),Math.Max(area.Top,Math.Min(area.Bottom-Height,top)));
    }
    protected override void Dispose(bool disposing){if(disposing){dismissal.Dispose();hints.Dispose();heading.Dispose();model.Dispose();small.Dispose();number.Dispose();}base.Dispose(disposing);}
}
