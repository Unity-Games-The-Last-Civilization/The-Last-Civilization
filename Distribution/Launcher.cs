using System;
using System.IO;
using System.Threading;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

[assembly: AssemblyTitle("最後的文明")]
[assembly: AssemblyProduct("最後的文明")]
[assembly: AssemblyDescription("Windows x64 遊戲啟動器")]
[assembly: AssemblyVersion("1.0.0.0")]

public sealed class Launcher : Form {
    readonly Image background;
    readonly Stream resource;
    readonly Button retry=new Button(), local=new Button(), update=new Button();
    readonly Updater updater;
    readonly Color gold=Color.FromArgb(247,198,104);
    string state="正在啟動遊戲",version="",error="";
    long done,total;
    bool busy;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=40};
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread] static void Main(){
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        bool first;
        using(var mutex=new Mutex(true,@"Local\TLC.Distribution.Windows64",out first)){
            if(!first){MessageBox.Show("啟動器正在執行。","最後的文明");return;}
            using(var window=new Launcher(new Feed(),AppDomain.CurrentDomain.BaseDirectory,Updater.StartPlayer)){
                window.Shown+=delegate{window.Begin(false);};
                Application.Run(window);
            }
        }
    }
    public Launcher(Feed feed,string root,Action<string> start) {
        Text="最後的文明";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        DoubleBuffered=true;
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        var area=Screen.PrimaryScreen.WorkingArea;
        int unit=Math.Min(120,Math.Min((area.Width-24)/16,(area.Height-56)/9));
        ClientSize=new Size(unit*16,unit*9);
        resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Factory.png");
        background=Image.FromStream(resource);
        updater=new Updater(root,feed,Render,start);
        update.Text="更新";
        retry.Text="重試";
        local.Text="啟動本機版";
        foreach(Button b in new[]{retry,local,update}){
            b.Visible=false;
            b.BackColor=b!=local?gold:Color.FromArgb(37,34,28);
            b.ForeColor=b!=local?Color.Black:gold;
            b.FlatStyle=FlatStyle.Flat;
            b.FlatAppearance.BorderColor=gold;
            b.Cursor=Cursors.Hand;
            Controls.Add(b);
        }
        update.Click+=delegate{if(update.Visible)Begin(false,true);};
        retry.Click+=delegate{Begin(false);};
        local.Click+=delegate{Begin(true);};
        FormClosing+=(s,e)=>{if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        timer.Tick+=delegate{if(total==0 && busy)Invalidate();};
        timer.Start();
    }
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();if(background!=null)background.Dispose();if(resource!=null)resource.Dispose();}
        base.Dispose(disposing);
    }
    protected override void OnClientSizeChanged(EventArgs e){
        base.OnClientSizeChanged(e);
        if(retry==null || ClientSize.Width==0)return;
        float s=ClientSize.Width/1280f;
        foreach(Button b in new[]{retry,local,update}){
            b.SetBounds((int)((b!=local?1098:916)*s),(int)(622*s),(int)(164*s),(int)(46*s));
            b.Font=new Font("Microsoft JhengHei UI",19*s,FontStyle.Bold,GraphicsUnit.Pixel);
        }
    }
    public async void Begin(bool offline,bool confirm=false) {
        if(busy)return;
        busy=true;error="";update.Visible=retry.Visible=local.Visible=false;
        try{
            await Task.Run(()=>{
                if(offline)updater.StartLocal();
                else if(confirm)updater.ConfirmUpdate();
                else updater.Update();
            });
            busy=false;
            if(!offline && updater.PendingVersion!=null){
                state="有新版本可用";
                update.Visible=true;
                update.Select();
                Invalidate();
                return;
            }
            Close();
        }catch(Exception ex){
            busy=false;total=0;
            bool available=false;
            try{
                var installed=updater.Local();
                available=installed!=null;
                version=available?installed.version:"";
            }catch{version="";}
            state=offline?"啟動失敗":"更新失敗";
            error=ex is InvalidDataException?ex.Message:
                ex is System.Net.WebException?"無法連線至 GitHub，請確認網路後重試。":
                ex is UnauthorizedAccessException?"請將啟動器放在可寫入的資料夾後重試。":
                ex is IOException?"請檢查磁碟空間，並關閉執行中的遊戲後重試。":"無法確認正式發布資訊，請稍後重試。";
            if(!available)error+="　尚無可啟動的本機版本。";
            retry.Visible=true;local.Visible=available;
            Invalidate();
        }
    }
    public void Render(string label,string number,long current,long length) {
        if(InvokeRequired){Invoke(new Status(Render),label,number,current,length);return;}
        bool skip=total==length && length>0 && label==state && current<length && current-done<length/1000;
        if(skip)return;
        state=label;version=number;done=current;total=length;Refresh();
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.ScaleTransform(ClientSize.Width/1280f,ClientSize.Height/720f);
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        float k=Math.Max(1280f/background.Width,720f/background.Height);
        g.DrawImage(background,(1280-k*background.Width)/2,(720-k*background.Height)/2,k*background.Width,k*background.Height);
        var ink=Color.FromArgb(15,14,13);
        using(var shade=new LinearGradientBrush(new Rectangle(0,320,1280,400),Color.Transparent,ink,90f)){
            shade.WrapMode=WrapMode.TileFlipXY;
            shade.InterpolationColors=new ColorBlend{Positions=new[]{0f,.42f,.7f,1f},
                Colors=new[]{Color.FromArgb(0,ink),Color.FromArgb(116,ink),Color.FromArgb(238,ink),ink}};
            g.FillRectangle(shade,0,320,1280,400);
        }
        using(var brush=new SolidBrush(gold)){
            for(int i=0;i<3;i++)g.FillPolygon(brush,new[]{new Point(65+i*11,475),new Point(72+i*11,475),new Point(66+i*11,491),new Point(59+i*11,491)});
            Draw(g,"T H E   L A S T   C I V I L I Z A T I O N",108,472,600,24,15,gold,true);
            Draw(g,"最後的文明",54,496,660,82,62,Color.FloralWhite,true);
            Draw(g,version==""?"WINDOWS  /  x64":"WINDOWS  /  x64      v"+version,718,536,500,35,18,gold,true,true);
            Draw(g,state,60,583,600,36,23,Color.White,true);
            if(update.Visible){
                Draw(g,"最新版本  v"+updater.PendingVersion+"　　按「更新」下載並安裝。",60,628,1000,75,18,Color.Wheat,false);
            }else if(error!=""){
                Draw(g,error,60,628,830,75,18,Color.Wheat,false);
            }else{
                g.FillRectangle(Brushes.DimGray,62,640,1156,5);
                if(total>0){
                    double ratio=(double)done/total;
                    g.FillRectangle(brush,62,640,(float)(1156*ratio),5);
                    string text=String.Format("{0:N1} / {1:N1} MiB     {2:0.0}%",done/1048576d,total/1048576d,Math.Floor(ratio*1000)/10);
                    Draw(g,text,615,584,603,35,20,Color.White,false,true);
                }else{
                    float phase=(Environment.TickCount&2047)/2048f;
                    g.FillRectangle(brush,62+980*(1-Math.Abs(phase*2-1)),640,176,5);
                }
            }
        }
    }
    static void Draw(Graphics g,string text,int x,int y,int w,int h,int size,Color c,bool bold,bool right=false){
        using(var f=new Font("Microsoft JhengHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(c))
        using(var fmt=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near})
            g.DrawString(text,f,b,new RectangleF(x,y,w,h),fmt);
    }
}
