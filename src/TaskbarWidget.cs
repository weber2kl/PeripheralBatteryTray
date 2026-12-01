using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class TaskbarWidget : Control {
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int left,top,right,bottom; }
    delegate bool Visit(IntPtr hwnd,IntPtr arg);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder cls,int capacity);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr parent,Visit callback,IntPtr arg);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);

    readonly string[] labels={"—","—"}, descriptions={"Мышь","Наушники"};
    readonly ContextMenuStrip[] menus;
    readonly ToolTip tip=new ToolTip();
    // Alpha 1 keeps the spaces hit-testable. Windows passes clicks through alpha 0.
    sealed class ClickSurface : Control {
        readonly TaskbarWidget owner;
        [DllImport("user32")]static extern bool SetLayeredWindowAttributes(IntPtr w,uint color,byte opacity,uint flags);
        public ClickSurface(TaskbarWidget owner){this.owner=owner;BackColor=Color.Black;}
        protected override CreateParams CreateParams {
            get {var p=base.CreateParams;p.Parent=owner.host;p.Style=0x50000000;p.ExStyle=0x08080004;return p;}
        }
        public void Detach(){if(IsHandleCreated)DestroyHandle();}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SetLayeredWindowAttributes(Handle,0,1,2);}
        protected override void WndProc(ref Message message){
            // The shell owns the parent window. Consume WM_CONTEXTMENU here so
            // Explorer cannot replace our device menu with its taskbar menu.
            if(message.Msg==0x204){Capture=true;message.Result=IntPtr.Zero;return;}
            if(message.Msg==0x205){
                Capture=false;
                Point point=Cursor.Position;
                var menu=owner.menus[owner.At(owner.PointToClient(point))];
                var settle=new Timer{Interval=100};
                settle.Tick+=(s,e)=>{settle.Dispose();if(!menu.IsDisposed)menu.Show(point);};
                settle.Start();message.Result=IntPtr.Zero;return;
            }
            if(message.Msg==0x7b){message.Result=IntPtr.Zero;return;}
            base.WndProc(ref message);
        }
        protected override void OnMouseUp(MouseEventArgs e){owner.OnMouseUp(e);}
        protected override void OnMouseMove(MouseEventArgs e){owner.OnMouseMove(e);}
        protected override void OnMouseLeave(EventArgs e){owner.OnMouseLeave(e);}
    }
    readonly ClickSurface surface;
    IntPtr host;
    public event Action<Rectangle> OpenDetails;
    int hovered=-1;
    public TaskbarWidget(ContextMenuStrip[] menus) {
        this.menus=menus;surface=new ClickSurface(this);
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        TabStop=false;
        AccessibleRole=AccessibleRole.Pane;
        Name="PeripheralBatteryWidget";
    }
    protected override CreateParams CreateParams {
        get {var p=base.CreateParams;p.Parent=host;p.Style=0x50000000;p.ExStyle=0x08000000;return p;}
    }
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p,IntPtr after,string cls,string text);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr w,out Rect rect);
    IntPtr band,notify;
    int reservedRight, originalRight;
    public bool Attach() {
        var bar=FindWindow("Shell_TrayWnd",null);
        band=FindWindowEx(bar,IntPtr.Zero,"ReBarWindow32",null);
        notify=FindWindowEx(bar,IntPtr.Zero,"TrayNotifyWnd",null);
        Rect br,tr,rr;
        if(bar==IntPtr.Zero || band==IntPtr.Zero || notify==IntPtr.Zero || !GetWindowRect(bar,out br) || !GetWindowRect(notify,out tr) || !GetWindowRect(band,out rr) || br.right-br.left<br.bottom-br.top) {
            surface.Detach();if(IsHandleCreated)DestroyHandle(); return false;
        }
        if(host!=bar && IsHandleCreated){surface.Detach();DestroyHandle();}
        host=bar;
        int width=Math.Min(136,Math.Max(118,(br.bottom-br.top)*2+20));
        int right=tr.left-2, left=right-width;
        if(rr.right>left || rr.right==reservedRight){
            if(rr.right!=reservedRight)originalRight=rr.right;
            if(left>rr.left+100 && rr.right!=left)SetWindowPos(band,IntPtr.Zero,0,0,left-rr.left,rr.bottom-rr.top,0x16);
            reservedRight=left;
        }
        if(!SetWindowPos(Handle,IntPtr.Zero,left-br.left,0,width,br.bottom-br.top,0x50))return false;
        return SetWindowPos(surface.Handle,IntPtr.Zero,left-br.left,0,width,br.bottom-br.top,0x50);
    }
    void ReleaseSpace(){
        Rect r,t;
        if(band!=IntPtr.Zero && notify!=IntPtr.Zero && GetWindowRect(band,out r) && GetWindowRect(notify,out t) && r.right==reservedRight)
            SetWindowPos(band,IntPtr.Zero,0,0,Math.Min(t.left,Math.Max(originalRight,r.right))-r.left,r.bottom-r.top,0x16);
    }
    public void Reading(int i,string name,string status) {
        string value=status;
        if(status.Contains("Последнее показание")) {
            var rest=status.Substring(status.IndexOf("Последнее показание",StringComparison.Ordinal)+"Последнее показание".Length).Trim();
            value=rest.Split(' ')[0];
            value="·"+value;
        } else if(status.Contains("%")) value=status.Substring(0,status.IndexOf('%')+1);
        else value="—";
        value=value.TrimStart('·','≈');
        labels[i]=value;descriptions[i]=name+" · "+status;
        AccessibleName=string.Join("; ",descriptions);
        if(hovered==i)tip.SetToolTip(surface,descriptions[i]);
        if(IsHandleCreated)Invalidate();
    }
    static GraphicsPath Rounded(float x,float y,float w,float h,float r) {
        var p=new GraphicsPath();float d=2*r;p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
        p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();return p;
    }
    internal static void Glyph(Graphics g,int index,Rectangle area,Color color,Color background) {
        var state=g.Save();
        g.TranslateTransform(area.X,area.Y);g.ScaleTransform(area.Width/32f,area.Height/32f);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var ink=new SolidBrush(color)) using(var cut=new SolidBrush(background)) {
            if(index==0) {
                using(var body=Rounded(6,1,20,30,9))g.FillPath(ink,body);
                using(var wheel=Rounded(14,5,4,8,2))g.FillPath(cut,wheel);
            } else {
                using(var band=new Pen(color,3.8f)){band.StartCap=band.EndCap=LineCap.Round;g.DrawArc(band,3,3,26,28,180,180);}
                using(var left=Rounded(2,15,8,14,3.3f))g.FillPath(ink,left);
                using(var right=Rounded(22,15,8,14,3.3f))g.FillPath(ink,right);
            }
        }
        g.Restore(state);
    }
    bool Stacked {get{return Width<118 && Height>=32;}}
    int At(Point p){return Stacked?(p.Y<Height/2?0:1):(p.X<Width/2?0:1);}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);int i=At(e.Location);if(hovered!=i){hovered=i;tip.SetToolTip(surface,descriptions[i]);Invalidate();}}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hovered=-1;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left && OpenDetails!=null)OpenDetails(RectangleToScreen(ClientRectangle));else if(e.Button==MouseButtons.Right)menus[At(e.Location)].Show(Cursor.Position);}
    protected override void OnPaint(PaintEventArgs e) {
        Color bg=SystemColors.Control,fg=SystemColors.ControlText;
        if(!SystemInformation.HighContrast) {
            bool light=Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0))==1;
            // The taskbar can use a custom accent independently of the system theme.
            COLORREFS colors=ReadBarColor(light);
            bg=colors.Background;fg=colors.Foreground;
        }
        if(Width<1 || Height<1)return;
        string key=Width+"|"+Height+"|"+bg.ToArgb()+"|"+fg.ToArgb()+"|"+labels[0]+"|"+labels[1]+"|"+descriptions[0]+"|"+descriptions[1];
        if(key!=paintKey) {
            using(var frame=new Bitmap(Width,Height)) {
                using(var graphics=Graphics.FromImage(frame))PaintReadings(graphics,bg,fg);
                // A shaped child window leaves the taskbar compositor visible between glyphs.
                var outline=new Region(); outline.MakeEmpty();
                for(int y=0;y<frame.Height;y++) {
                    int x=0;
                    while(x<frame.Width) {
                        while(x<frame.Width && frame.GetPixel(x,y).ToArgb()==bg.ToArgb())x++;
                        int start=x;
                        while(x<frame.Width && frame.GetPixel(x,y).ToArgb()!=bg.ToArgb())x++;
                        if(x>start)outline.Union(new Rectangle(start,y,x-start,1));
                    }
                }
                paintKey=key;
                Region=outline;
            }
        }
        PaintReadings(e.Graphics,bg,fg);
    }
    string paintKey;
    void PaintReadings(Graphics g,Color bg,Color fg) {
        g.Clear(bg);
        for(int i=0;i<2;i++){
            var cell=Stacked?new Rectangle(0,i*Height/2,Width,Height/2):new Rectangle(i*Width/2,0,Width/2,Height);
            int icon=Math.Min(22,Math.Min(cell.Height-4,cell.Width/3));
            int px=Stacked?13:Math.Min(16,Math.Max(11,(cell.Width-4)/4));
            using(var font=new Font("Segoe UI",px,FontStyle.Regular,GraphicsUnit.Pixel)){
                const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter;
                int tw=TextRenderer.MeasureText(g,"100%",font,new Size(400,100),flags).Width;
                int x=cell.Left+Math.Max(1,(cell.Width-icon-2-tw)/2);
                Glyph(g,i,new Rectangle(x,cell.Y+(cell.Height-icon)/2,icon,icon),fg,bg);
                int percent; bool low=int.TryParse(labels[i].TrimEnd('%'),out percent) && percent<=15 && !descriptions[i].Contains("Последнее показание");
                Color textColor=low?(bg.GetBrightness()>.58f?Color.DarkRed:Color.LightSalmon):fg;
                if(!SystemInformation.HighContrast && descriptions[i].Contains("Последнее показание"))
                    textColor=bg.GetBrightness()>.58f?Color.FromArgb(90,93,97):Color.FromArgb(174,178,184);
                TextRenderer.DrawText(g,labels[i],font,new Rectangle(x+icon+2,cell.Top,Math.Max(1,cell.Right-x-icon-5),cell.Height),textColor,flags|TextFormatFlags.Right);
            }
        }
    }
    struct COLORREFS { public Color Background,Foreground; }
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
    [DllImport("gdi32")] static extern uint GetPixel(IntPtr dc,int x,int y);
    COLORREFS ReadBarColor(bool light) {
        Color bg=light?Color.FromArgb(235,235,235):Color.FromArgb(35,35,35);
        var bar=FindWindow("Shell_TrayWnd",null); Rect r;
        if(bar!=IntPtr.Zero && GetClientRect(bar,out r)) {
            var dc=GetDC(bar);
            if(dc!=IntPtr.Zero){uint p=GetPixel(dc,r.right/2,2);ReleaseDC(bar,dc);if(p!=0xffffffff) bg=Color.FromArgb((int)(p&255),(int)((p>>8)&255),(int)((p>>16)&255));}
        }
        return new COLORREFS{Background=bg,Foreground=bg.GetBrightness()>.58f?Color.FromArgb(30,30,30):Color.WhiteSmoke};
    }
    protected override void Dispose(bool disposing){if(disposing){ReleaseSpace();tip.Dispose();surface.Dispose();}base.Dispose(disposing);}
}

