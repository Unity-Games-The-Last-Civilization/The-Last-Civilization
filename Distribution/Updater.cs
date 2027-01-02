using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public class BuildInfo {
    public string version, commit, platform, builtUtc, playerSha256, unitySha256, dataSha256;
    public Version Number {
        get {
            if (!Regex.IsMatch(version ?? "", @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)\z"))
                throw new InvalidDataException("版本格式錯誤");
            return Version.Parse(version);
        }
    }
}
public class Manifest : BuildInfo {
    public string url, sha256, launcherUrl, launcherSha256;
    public long size;
}
public class Release {
    public bool? draft, prerelease;
    public string tag_name;
    public Asset[] assets;
}
public class Asset {
    public string name, browser_download_url, digest, state;
    public long size;
}
public delegate void Status(string state,string version,long done,long total);

public class Feed {
    const string Repo="Unity-Games-The-Last-Civilization/The-Last-Civilization";
    public const string Prefix="https://github.com/"+Repo+"/releases/download/v";
    public const string Package="Windows-x64.zip";
    public virtual void Fetch(string url,Stream dest,long limit,Status progress,string version) {
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var uri=new Uri(url);
        for(int hops=0;hops<6;hops++) {
            if(uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo!="" ||
                !(uri.Host=="api.github.com" || uri.Host=="github.com" || uri.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("下載來源不符");
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent="TLC-Launcher/1.0";
            req.AllowAutoRedirect=false;
            req.Timeout=15000;
            req.ReadWriteTimeout=30000;
            using(var response=(HttpWebResponse)req.GetResponse()) {
                if((int)response.StatusCode>=300 && (int)response.StatusCode<400) {
                    uri=new Uri(uri,response.Headers["Location"]);continue;
                }
                if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>limit)
                    throw new InvalidDataException("下載回應異常");
                using(var input=response.GetResponseStream()) {
                    byte[] buf=new byte[131072];
                    int read; long sum=0;
                    while((read=input.Read(buf,0,buf.Length))>0){
                        sum+=read;
                        if(sum>limit)throw new InvalidDataException("檔案超出預定大小");
                        dest.Write(buf,0,read);
                        if(progress!=null) progress("正在下載遊戲",version,sum,limit);
                    }
                    if(response.ContentLength>=0 && sum!=response.ContentLength)throw new EndOfStreamException();
                }
                return;
            }
        }
        throw new InvalidDataException("下載重新導向次數過多");
    }
    T Json<T>(string url,string digest=null) {
        using(var ms=new MemoryStream()){
            Fetch(url,ms,1024*1024,null,"");
            ms.Position=0;
            if(digest!=null && digest!="sha256:"+Updater.Hash(ms)) throw new InvalidDataException("資訊驗證失敗");
            return new JavaScriptSerializer().Deserialize<T>(Encoding.UTF8.GetString(ms.ToArray()));
        }
    }
    public Manifest Latest() {
        var r=Json<Release>("https://api.github.com/repos/"+Repo+"/releases/latest");
        if(r==null || r.draft!=false || r.prerelease!=false || r.assets==null ||
            !Regex.IsMatch(r.tag_name??"", @"^v[0-9]+\.[0-9]+\.[0-9]+\z"))
            throw new InvalidDataException("尚無相容的正式版本");
        string root=Prefix+r.tag_name.Substring(1)+"/";
        var meta=r.assets.Single(x=>x.name=="manifest.json" && x.state=="uploaded");
        var zip=r.assets.Single(x=>x.name==Package && x.state=="uploaded");
        if(meta.browser_download_url!=root+"manifest.json" || meta.digest==null || zip.browser_download_url!=root+Package)
            throw new InvalidDataException("發布來源不符");
        var m=Json<Manifest>(meta.browser_download_url,meta.digest);
        if(m==null || "v"+m.Number.ToString()!=r.tag_name || m.platform!="Windows-x64" ||
            m.url!=root+Package || m.size<1 || m.size>=2147483648L || m.size!=zip.size ||
            !Regex.IsMatch(m.commit??"", "^[0-9a-f]{40}$") || !Regex.IsMatch(m.sha256??"", "^[0-9a-f]{64}$") ||
            zip.digest!="sha256:"+m.sha256)throw new InvalidDataException("發布清單不符");
        return m;
    }
}

public class Updater {
    public const string Exe="最後的文明.exe", Data="最後的文明_Data", Info="version.json";
    readonly string root, game, backup;
    readonly Feed feed;
    readonly Status show;
    readonly Action<string> run;
    public Updater(string path,Feed source,Status status,Action<string> start) {
        root=Path.GetFullPath(path);
        game=Path.Combine(root,"Game");
        backup=Path.Combine(root,".previous");
        feed=source;show=status;run=start;
    }
    public static string Hash(Stream data) {
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(data)).Replace("-","").ToLowerInvariant();
    }
    static string HashFile(string file) {using(var stream=File.OpenRead(file))return Hash(stream);}
    static void Regular(string path) {
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("不支援連結路徑");
    }
    static BuildInfo Inspect(string dir,BuildInfo expected=null) {
        Regular(dir);
        string data=Path.Combine(dir,Data);
        Regular(data);
        var marker=Path.Combine(dir,Info);
        Regular(marker);
        if(new FileInfo(marker).Length>32768)throw new InvalidDataException();
        var v=new JavaScriptSerializer().Deserialize<BuildInfo>(File.ReadAllText(marker));
        if(v.Number.Major<0 || v.platform!="Windows-x64" || !Regex.IsMatch(v.commit??"","^[a-f0-9]{40}$") ||
            (expected!=null && (v.version!=expected.version || v.commit!=expected.commit ||
            v.playerSha256!=expected.playerSha256 || v.unitySha256!=expected.unitySha256 || v.dataSha256!=expected.dataSha256)))
            throw new InvalidDataException("安裝版本不符");
        string exe=Path.Combine(dir,Exe),dll=Path.Combine(dir,"UnityPlayer.dll"),assets=Path.Combine(data,"globalgamemanagers");
        foreach(var f in new[]{exe,dll,assets,Path.Combine(data,"level0"),Path.Combine(data,"Managed","Assembly-CSharp.dll")})Regular(f);
        if(HashFile(exe)!=v.playerSha256 || HashFile(dll)!=v.unitySha256 || HashFile(assets)!=v.dataSha256)
            throw new InvalidDataException("遊戲檔案驗證失敗");
        return v;
    }
    public static void Extract(string file,string dest) {
        string prefix=Path.GetFullPath(dest)+Path.DirectorySeparatorChar;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining=16L*1024*1024*1024;
        using(var zip=ZipFile.OpenRead(file)){
            if(zip.Entries.Count>50000)throw new InvalidDataException();
            foreach(var entry in zip.Entries){
                string name=entry.FullName.Replace('\\','/');
                if(name.Split('/').Any(s=>s.Length==0 || s.EndsWith(" ") || s.EndsWith(".") ||
                    s.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    Regex.IsMatch(s,@"^(CON|AUX|NUL|PRN|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase)))
                    throw new InvalidDataException("套件路徑不合法");
                var full=Path.GetFullPath(Path.Combine(dest,name));
                if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || !names.Add(full) ||
                    (entry.ExternalAttributes & 0x400)!=0 || ((entry.ExternalAttributes>>16)&0xf000)==0xa000 ||
                    entry.Length<0 || entry.Length>remaining)throw new InvalidDataException("套件結構無效");
                remaining-=entry.Length;
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                using(var src=entry.Open())
                using(var dst=new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    var buf=new byte[131072];int n;
                    while((n=src.Read(buf,0,buf.Length))>0){
                        if(dst.Length+n>entry.Length)throw new InvalidDataException();
                        dst.Write(buf,0,n);
                    }
                    if(dst.Length!=entry.Length)throw new EndOfStreamException();
                }
            }
        }
    }

    // A scanner or indexer can hold an open handle immediately after extraction.
    static void Move(string from,string to) {
        for(int attempt=0;;attempt++){
            try{Directory.Move(from,to);return;}
            catch(IOException e){
                int code=e.HResult & 65535;
                if(attempt==15 || (code!=5 && code!=32 && code!=33))throw;
                System.Threading.Thread.Sleep(250);
            }
        }
    }
    public BuildInfo Local() {
        if(!Directory.Exists(game) && Directory.Exists(backup)){
            Inspect(backup);
            Move(backup,game);
        }
        return Directory.Exists(game)?Inspect(game):null;
    }
    static void EnsureIdle() {
        using(var current=Process.GetCurrentProcess()) {
            foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))
                using(p)if(p.Id!=current.Id && !p.HasExited)
                    throw new IOException("遊戲或啟動器正在執行，請先關閉後再試");
        }
    }
    public void StartLocal() {
        EnsureIdle();
        var info=Local();
        if(info==null)throw new FileNotFoundException("尚未安裝遊戲");
        show("正在啟動正式遊戲",info.version,0,0);
        run(Path.Combine(game,Exe));
    }
    public static void StartPlayer(string file) {
        if(HashFile(file)==HashFile(System.Reflection.Assembly.GetEntryAssembly().Location))
            throw new InvalidDataException("執行檔重複");
        var spec=new ProcessStartInfo(file){WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false};
        using(var proc=Process.Start(spec)){
            if(proc==null)throw new IOException("Windows 未啟動遊戲");
            proc.WaitForInputIdle(60000);
            if(proc.HasExited)
                throw new IOException("遊戲啟動未完成");
        }
    }
    Manifest pending;
    public string PendingVersion { get { return pending==null ? null : pending.version; } }

    public void Update() {
        pending=null;
        EnsureIdle();
        var old=Local();
        show("正在檢查更新",old==null?"":old.version,0,0);
        var m=feed.Latest();
        if(old!=null && m.Number<=old.Number){
            if(old.Number==m.Number && old.commit!=m.commit)throw new InvalidDataException("相同版本的來源不一致");
            StartLocal();return;
        }
        if(old!=null) {
            pending=m;
            return;
        }
        Install(m,null);
    }

    public void ConfirmUpdate() {
        // Consume exactly the verified offer shown to the player, once.
        var offer=System.Threading.Interlocked.Exchange(ref pending,null);
        if(offer==null)return;
        EnsureIdle();
        var installed=Local();
        if(installed==null || offer.Number<=installed.Number)
            throw new InvalidDataException("本機版本已變更，請重新檢查。");
        Install(offer,installed);
    }

    void Install(Manifest m,BuildInfo old) {
        var stage=Path.Combine(root,".install-"+Guid.NewGuid().ToString("N"));
        var file=Path.Combine(stage,"download.zip");
        var candidate=Path.Combine(stage,"Game");
        Directory.CreateDirectory(stage);
        try {
            show("正在下載遊戲",m.version,0,m.size);
            using(var dst=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                feed.Fetch(m.url,dst,m.size,show,m.version);
                dst.Flush(true);
                if(dst.Length!=m.size)throw new InvalidDataException("下載不完整");
            }
            show("正在驗證檔案",m.version,0,0);
            if(HashFile(file)!=m.sha256)throw new InvalidDataException("SHA-256 驗證失敗");
            show(old==null?"正在安裝遊戲":"正在更新遊戲",m.version,0,0);
            Extract(file,candidate);
            Inspect(candidate,m);
            EnsureIdle();
            if(Directory.Exists(backup)){
                Inspect(backup);
                Move(backup,Path.Combine(stage,"retired"));
            }
            if(old!=null)Move(game,backup);
            bool moved=false;
            try {
                Move(candidate,game);
                moved=true;
                Inspect(game,m);
                StartLocal();
            }catch{
                if(moved)Move(game,candidate);
                if(old!=null)Move(backup,game);
                throw;
            }
            show("更新完成",m.version,m.size,m.size);
        } finally {
            try{Directory.Delete(stage,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
