using System;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Net;
using System.Windows.Forms;
using System.Web.Script.Serialization;

class Fixture : Feed {
    public Manifest m;
    public string file,mode;
    public int downloads;
    public long packageBytes;
    byte[] manifest;
    public readonly JavaScriptSerializer json=new JavaScriptSerializer();
    static string Digest(byte[] bytes){return "sha256:"+Updater.Hash(new MemoryStream(bytes));}
    public override void Fetch(string url,Stream dest,long max,Status progress,string version) {
        byte[] bytes;
        if(mode=="offline")throw new WebException();
        if(url.StartsWith("https://api.github.com/")){
            // The digest and the next response must describe the same immutable bytes.
            manifest=Encoding.UTF8.GetBytes(json.Serialize(m));
            var r=new Release{tag_name="v"+m.version,draft=mode=="draft",prerelease=mode=="preview",
                assets=new[]{
                    new Asset{name="manifest.json",state="uploaded",browser_download_url=Prefix+m.version+"/manifest.json",digest=Digest(manifest)},
                    new Asset{name=Package,state="uploaded",browser_download_url=m.url,size=m.size,digest="sha256:"+m.sha256}
                }};
            bytes=Encoding.UTF8.GetBytes(json.Serialize(r));
        }else if(url==m.url){
            downloads++;
            if(mode=="interrupt")throw new IOException();
            if(mode=="short"){dest.WriteByte(1);packageBytes++;return;}
            using(var stream=File.OpenRead(file)){
                byte[] buf=new byte[131072]; int n;
                while((n=stream.Read(buf,0,buf.Length))!=0){
                    dest.Write(buf,0,n);packageBytes+=n;
                    progress("正在下載遊戲",version,dest.Position,max);
                }
            }
            return;
        }else if(url.EndsWith("/manifest.json") && manifest!=null)bytes=manifest;
        else throw new Exception("unexpected URL");
        dest.Write(bytes,0,bytes.Length);
    }
}
class Tests {
    static string work,root,current,logDir;
    static int launches;
    static bool rejectStart,shot,failedAfterSwap;
    static Launcher form;
    static Fixture source=new Fixture();
    static string Hash(string f){using(var stream=File.OpenRead(f))return Updater.Hash(stream);}
    static void Check(bool result,string description){
        if(!result)throw new Exception("FAIL "+description);
        Console.WriteLine("PASS "+description);
    }
    static void Progress(string status,string version,long done,long size) {
        if(done==0 || done==size) Console.WriteLine("{0} v{1} {2}/{3}",status,version,done,size);
        if(!shot && done>0 && done<size && done>=size*0.43){
            shot=true;
            foreach(int width in new[]{1280,1920}){
                form.ClientSize=new Size(width,width*9/16);
                Check(form.ClientSize.Width==width && form.ClientSize.Height==width*9/16,"client size "+width);
                form.Render(status,version,done,size);
                using(var b=new Bitmap(width,width*9/16)){
                    // Capture the actual paint handler offscreen without WM_PRINT's screen-size clipping.
                    using(var graphics=Graphics.FromImage(b))
                    using(var paint=new PaintEventArgs(graphics,new Rectangle(Point.Empty,b.Size))){
                        typeof(Launcher).GetMethod("OnPaint",System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.NonPublic).Invoke(form,new object[]{paint});
                    }
                    Check(b.GetPixel(width-4,b.Height-4).A==255 && b.GetPixel(width/10,(int)(642*width/1280f)).R>200,"full paint + progress "+width);
                    b.Save(Path.Combine(logDir,"Launcher-"+width+".png"),ImageFormat.Png);
                }
            }
        }
    }
    static void Start(string file) {
        if(rejectStart){failedAfterSwap=true;throw new IOException("simulated start failure");}
        Check(file==Path.Combine(root,"Game",Updater.Exe) && Hash(file)==current,"launch path and installed PE");
        launches++;
        // Only run the real Unity Player under a disposable, dedicated, non-interactive test account.
        if(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).EndsWith(@"\CodexSandboxOffline")){
            string log=Path.Combine(logDir,"unity-"+launches+".log");
            var si=new ProcessStartInfo(file,"-batchmode -logFile \""+log+"\""){
                UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file),WindowStyle=ProcessWindowStyle.Hidden};
            using(var p=Process.Start(si)){
                try{
                    for(int i=0;i<120 && !p.WaitForExit(250);i++){
                        if(!File.Exists(log))continue;
                        using(var r=new StreamReader(File.Open(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))){
                            if(r.ReadToEnd().Contains("Main menu shown")){
                                Console.WriteLine("PASS Windows Player batchmode menu "+p.Id);
                                return;
                            }
                        }
                    }
                    throw new Exception("Player menu missing");
                }finally{if(!p.HasExited){p.Kill();p.WaitForExit();}}
            }
        }
        Console.WriteLine("Process execution omitted outside the disposable account");
    }
    static void Reject(Action action,string test,Type exceptionType){
        try{action();}catch(Exception ex){
            if(ex.GetType()!=exceptionType)throw;
            Console.WriteLine("PASS rejected "+test+" "+ex.GetType().Name);
            return;
        }
        throw new Exception("Accepted "+test);
    }
    static string Tiny(string entry) {
        var name=Path.Combine(work,Guid.NewGuid().ToString()+".zip");
        using(var zip=ZipFile.Open(name,ZipArchiveMode.Create))
        using(var writer=new StreamWriter(zip.CreateEntry(entry).Open()))writer.Write("invalid");
        return name;
    }
    static void SetPackage(string name,string version) {
        source.file=name;
        source.m.version=version;
        source.m.url=Feed.Prefix+version+"/"+Feed.Package;
        source.m.size=new FileInfo(name).Length;
        source.m.sha256=Hash(name);
    }
    [STAThread] static int Main(string[] args) {
        try {
            if(args.Length==1 && args[0]=="--preview")Preview();
            else {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Run(args);
            }
            return 0;
        }
        catch(Exception ex) {
            Console.Error.WriteLine(ex.GetType().Name);
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }
    // Local QA kit only. Seed a separate lower-version installation from the
    // isolated build. The production launcher never reads this feed.
    static void Preview(){
        string kit=AppDomain.CurrentDomain.BaseDirectory;
        source.file=Path.Combine(kit,Feed.Package);
        source.m=source.json.Deserialize<Manifest>(File.ReadAllText(Path.Combine(kit,"manifest.json")));
        string identity=File.ReadAllLines(Path.Combine(kit,"..","最後的文明","Game","最後的文明_Data","app.info"))[1];
        if(!identity.StartsWith("GDTest-") || Hash(source.file)!=source.m.sha256)
            throw new InvalidDataException("Expected isolated QA kit");
        // Keep the staging tree short even when the review kit has a long path.
        string test=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TLC-QA",identity,Guid.NewGuid().ToString("N"));
        Console.WriteLine("Preview folder: "+test);
        Directory.CreateDirectory(test);
        var installer=new Updater(test,source,delegate{},delegate{});
        installer.Update();
        string marker=Path.Combine(test,"Game",Updater.Info);
        var local=installer.Local();
        local.version="0.0.0";
        File.WriteAllText(marker,source.json.Serialize(local));
        Application.EnableVisualStyles();
        using(var ui=new Launcher(source,test,delegate(string path){
            if(File.ReadAllLines(Path.Combine(test,"Game","最後的文明_Data","app.info"))[1]!=identity)
                throw new InvalidDataException("Unexpected player identity");
            Updater.StartPlayer(path);
        })){
            ui.Shown+=delegate{ui.Begin(false);};
            Application.Run(ui);
        }
    }
    static void Run(string[] args) {
        work=args[0];logDir=args[1];
        root=Path.Combine(work,"安裝測試");
        if(Directory.Exists(root))throw new Exception("Use a fresh fixture");
        Directory.CreateDirectory(root);Directory.CreateDirectory(logDir);
        var path=Path.Combine(args[2],Feed.Package);
        source.m=source.json.Deserialize<Manifest>(File.ReadAllText(Path.Combine(args[2],"manifest.json")));
        current=source.m.playerSha256;
        Check(source.m.sha256==Hash(path) && source.m.size==new FileInfo(path).Length,"release SHA256 and size");
        Check(source.m.launcherSha256==Hash(Path.Combine(args[2],Updater.Exe)),"launcher SHA256");
        string version=source.m.version;
        using(form=new Launcher(source,root,Start)){
            // An embedded test surface avoids the desktop working-area clamp on top-level forms.
            form.TopLevel=false;
            form.FormBorderStyle=FormBorderStyle.None;
            var up=new Updater(root,source,Progress,Start);
            var save=Path.Combine(work,"progress.json");
            var settings=Path.Combine(work,"preferences.ini");
            File.WriteAllText(save,Guid.NewGuid().ToString());File.WriteAllText(settings,"volume=0.31");
            string saveHash=Hash(save), settingsHash=Hash(settings);
            foreach(string mode in new[]{"offline","draft","preview"}){
                source.mode=mode; Reject(up.Update,mode,mode=="offline"?typeof(WebException):typeof(InvalidDataException));Check(up.Local()==null,"no installation");
            }
            source.mode="";
            source.file=path;
            up.Update();
            Check(launches==1 && up.Local().version==version && source.downloads==1,"first install");
            up.Update();
            Check(launches==2 && source.downloads==1,"same version, no redownload");
            // Use a separate full test ZIP with an independent version marker, identical game content.
            var newer=Path.Combine(work,"test-upgrade.zip");
            File.Copy(path,newer);
            var higher=source.m.Number;
            string next=higher.Major+"."+higher.Minor+"."+(higher.Build+1);
            using(var archive=ZipFile.Open(newer,ZipArchiveMode.Update)){
                var old=archive.GetEntry(Updater.Info);
                BuildInfo info;
                using(var reader=new StreamReader(old.Open()))info=source.json.Deserialize<BuildInfo>(reader.ReadToEnd());
                info.version=next;
                old.Delete();
                using(var writer=new StreamWriter(archive.CreateEntry(Updater.Info).Open()))writer.Write(source.json.Serialize(info));
            }
            SetPackage(newer,next);
            Action approve=delegate{up.Update();up.ConfirmUpdate();};
            foreach(var mode in new[]{"interrupt","short","offline"}){
                source.mode=mode;
                Reject(approve,mode,mode=="offline"?typeof(WebException):mode=="short"?typeof(InvalidDataException):typeof(IOException));Check(up.Local().version==version,"prior version intact");
            }
            source.mode="";
            string good=source.m.sha256;
            source.m.sha256=new string('a',64);
            Reject(approve,"SHA256",typeof(InvalidDataException));
            source.m.sha256=good;
            rejectStart=true;
            Reject(approve,"swapped then failed start",typeof(IOException));
            rejectStart=false;
            Check(failedAfterSwap && up.Local().version==version,"rollback after swap");
            source.mode="offline";up.StartLocal();source.mode="";
            int before=source.downloads;
            long bytesBefore=source.packageBytes;
            using(var ui=new Launcher(source,root,Start)){
                ui.ShowInTaskbar=false;
                var update=ui.Controls.OfType<Button>().Single(b=>b.Text=="更新");
                var retry=ui.Controls.OfType<Button>().Single(b=>b.Text=="重試");
                int phase=0;
                var elapsed=Stopwatch.StartNew();
                Exception failure=null;
                using(var poll=new System.Windows.Forms.Timer{Interval=30}){
                    poll.Tick+=delegate{
                        try{
                            if(elapsed.Elapsed.TotalMinutes>5)throw new TimeoutException("Launcher did not settle");
                            if(phase==0 && retry.Visible){
                                Check(ui.Controls.OfType<Button>().Any(b=>b.Text=="啟動本機版" && b.Visible),"offline retry and local actions");
                                source.mode="";
                                phase=1;
                                retry.PerformClick();
                            }else if(phase==1 && update.Visible){
                                Check(update.CanSelect && !retry.Visible,"update button after retry");
                                Check(ui.ClientRectangle.Contains(update.Bounds),"update button inside client");
                                using(var bmp=new Bitmap(ui.Width,ui.Height)){
                                    ui.DrawToBitmap(bmp,new Rectangle(Point.Empty,ui.Size));
                                    bmp.Save(Path.Combine(logDir,"Update.png"),ImageFormat.Png);
                                }
                                Check(source.downloads==before && source.packageBytes==bytesBefore && launches==3 &&
                                    up.Local().version==version && Directory.GetDirectories(root,".install-*").Length==0,
                                    "before click: downloads=0 packageBytes=0 launches=0 no staging");
                                phase=2;
                                update.PerformClick();
                                update.PerformClick();
                            }else if(phase>0 && retry.Visible)throw new Exception("Unexpected retry");
                        }catch(Exception ex){failure=ex;Application.ExitThread();}
                    };
                    source.mode="offline";
                    ui.Shown+=delegate{poll.Start();ui.Begin(false);};
                    Application.Run(ui);
                }
                if(failure!=null)throw failure;
                Check(phase==2 && ui.IsDisposed,"launch closed update form");
                Check(source.downloads==before+1 && source.packageBytes-bytesBefore==source.m.size,
                    "double click: downloads=1 packageBytes="+(source.packageBytes-bytesBefore));
            }
            Check(launches==4 && up.Local().version==next,"update + offline start");
            Check(Hash(Path.Combine(root,"Game",Updater.Exe))==current &&
                Directory.Exists(Path.Combine(root,"Game","最後的文明_Data")),"updated PE and Chinese data directory");
            SetPackage(path,version);
            int previous=source.downloads;
            up.Update();
            Check(source.downloads==previous && up.Local().version==next,"refuse downgrade");
            foreach(string entry in new[]{"../escape","a/../../bad","C:/bad","name:stream","CON.txt","name./x","nothing.txt"}){
                SetPackage(Tiny(entry),"9999.0.0");
                Reject(approve,entry,entry=="nothing.txt"?typeof(FileNotFoundException):typeof(InvalidDataException));
                Check(up.Local().version==next,"invalid package preserved installation");
            }
            Directory.Move(Path.Combine(root,"Game"),Path.Combine(work,"interrupted"));
            Check(up.Local().version==version,"recover interrupted swap");
            Check(Hash(save)==saveHash && Hash(settings)==settingsHash,"external data and preferences unchanged");
            Check(Directory.GetDirectories(root,".install-*").Length==0,"no residual staging");
        }
        Console.WriteLine("COMPLETE");
    }
}
