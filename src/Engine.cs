using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

static class Bridge {
    internal const string Machine="viodroid";
    internal static string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VioDroid");
    internal static string Bin=AppDomain.CurrentDomain.BaseDirectory;
    internal static string Home {get{return Path.Combine(Root,"environment");}}
    internal static string Engine {get{return Path.Combine(Bin,"violet.exe");}}
    internal const string EngineHash="d7586e175e6fd65674b7b6b74286a5166781338216d8e24a7864905fe4804f6f";
    internal static string Qemu;
    internal static JavaScriptSerializer Json {get{return new JavaScriptSerializer{MaxJsonLength=16777216};}}
    internal static string S(this Map x,string k){object v;return x!=null&&x.TryGetValue(k,out v)?Convert.ToString(v):"";}
    internal static Map Obj(this Map x,string k){object v;return x!=null&&x.TryGetValue(k,out v)?v as Map:null;}
    internal static string Hash(Stream input){return SystemImage.Hash(input);}
    internal static void CheckEngine(){
        using(var f=File.OpenRead(Engine))if(Hash(f)!=EngineHash)throw new InvalidDataException("运行引擎与此版本不匹配，请重新解压完整安装包。");
    }
    internal static Process Start(string args){
#if MANAGED
        throw new InvalidOperationException("Managed test build has no external engine.");
#else
        string binary=Engine;
        var info=new ProcessStartInfo(binary,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardError=true,RedirectStandardOutput=true,StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8};
        info.EnvironmentVariables["VIOLET_HOME"]=Home;
        info.EnvironmentVariables["VIOLET_EXEC"]=Machine;
        info.EnvironmentVariables["VIOLET_QEMU"]=Qemu??"";
        #if CHECKS
        if(Environment.GetEnvironmentVariable("VD_TEST_BOOT")=="1")info.EnvironmentVariables["VIOLET_BOOT_LOG"]="1";
        else
#endif
        info.EnvironmentVariables.Remove("VIOLET_BOOT_LOG");
        return Process.Start(info);
#endif
    }
    internal static Map Call(string op,object args){
        using(var child=Start(op+" --json-stdin")){
            var err=child.StandardError.ReadToEndAsync();var output=child.StandardOutput.ReadToEndAsync();
            var body=Encoding.UTF8.GetBytes(Json.Serialize(args));
            child.StandardInput.BaseStream.Write(body,0,body.Length);child.StandardInput.Close();
            child.WaitForExit();
            if(child.ExitCode!=0){
                var msg=err.Result;
                try{msg=Json.Deserialize<Map>(msg).S("error");}catch(ArgumentException){}catch(InvalidOperationException){}
                throw new IOException(string.IsNullOrWhiteSpace(msg)?"运行引擎没有返回结果。":msg.Trim());
            }
            return Json.Deserialize<Map>(output.Result);
        }
    }
    internal static void Save(string file,object value){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            byte[] bytes=Encoding.UTF8.GetBytes(Json.Serialize(value));
            using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                output.Write(bytes,0,bytes.Length);output.Flush(true);
            }
            if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}

sealed class AppEntry {
    public string Package {get;set;}
    public string Label {get;set;}
    public string Icon {get;set;}
    public bool Launchable {get;set;}
    public static bool Valid(string p){return p!=null&&p.Length<=220&&Regex.IsMatch(p,@"\A[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+\z");}
    public static bool Disk(string id){return id!=null&&Regex.IsMatch(id,@"\A[a-f0-9]{32}\z");}
    public static AppEntry Parse(Map m){
        string pkg=m.S("package");
        if(!Valid(pkg)||m.S("system")!="False")return null;
        var label=new string(m.S("label").Where(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(80).ToArray()).Trim();
        return new AppEntry{Package=pkg,Label=label.Length==0?pkg:label,Icon=m.S("icon_png"),Launchable=m.S("launchable")=="True"};
    }
}

sealed partial class Session {
    internal const string Iso="Bliss-v16.9.7-x86_64-OFFICIAL-foss-20241011.iso";
    internal const string OSName="VioDroidOS-1.0-Bliss-v16.9.7.iso";
    internal const string LegacyName="VioDroidOS-0.5-Bliss-v16.9.7.iso";
    string mounted=OSName;
    internal bool IsOS,Paused,Gpu,Audio,StartFailed;
    internal string Monitor="",BaseImage="";
    internal Features Options=new Features();
    const string name=Bridge.Machine;
    readonly Func<string,object,Map> call;
    internal string Disk="",Birth="";
    internal bool Online,Ready;
    internal List<AppEntry> Apps=new List<AppEntry>();
    internal string Config {get{return Path.Combine(Bridge.Root,"runtime.json");}}
    internal string Cache {get{return Path.Combine(Bridge.Root,"apps-"+Disk+".json");}}
    internal string SavedIso {get{return Path.Combine(Bridge.Home,"images",mounted);}}
    internal Session(Func<string,object,Map> invoke){call=invoke;}
    internal void Load(){
        if(File.Exists(Pending)){Refresh();Recover();}
        ReadConfig();
        Refresh();
        ReadCache();
        ReadHistory();
    }
    void ReadConfig(){
        IsOS=false;BaseImage="";Options=new Features();
        if(File.Exists(Config)){
            var cfg=Bridge.Json.Deserialize<Map>(File.ReadAllText(Config));
            Bridge.Qemu=cfg.S("qemu");BaseImage=cfg.S("source");
            IsOS=cfg.S("system")==SystemImage.Fingerprint;
            if(cfg.Obj("features")!=null)Options=Bridge.Json.ConvertToType<Features>(cfg["features"]);
        }
    }
    internal string CreateShortcut(string package,string disk){
        if(!AppEntry.Valid(package)||!AppEntry.Disk(disk)||disk!=Disk)return "stale-disk";
        var app=Apps.FirstOrDefault(a=>a.Package==package&&a.Launchable);
        if(app==null)return "not-found";
        try{Desktop.Shortcut(Desktop.Folder,app,disk);return "accepted";}
        catch(Exception){return "shortcut-error";}
    }
    internal string OfflineShortcut(string package,string disk){
        // Inventory and cached catalog only. No boot, recovery, or Android commands.
        Refresh();
        if(!AppEntry.Disk(disk)||disk!=Disk)return "stale-disk";
        ReadCache();
        return CreateShortcut(package,disk);
    }
    void ReadCache(){
        Apps.Clear();
        string index=Path.Combine(Bridge.Root,"catalog-index.json");
        if(File.Exists(index)&&new FileInfo(index).Length<1024){
            try{
                var previous=Bridge.Json.Deserialize<Map>(File.ReadAllText(index));
                if(previous.S("disk")==Disk&&AppEntry.Disk(previous.S("revision")))CatalogRevision=previous.S("revision");
            }catch(Exception){}
        }
        if(Disk!=""&&File.Exists(Cache)&&new FileInfo(Cache).Length<=16777216){
            try{Apps=Bridge.Json.Deserialize<List<AppEntry>>(File.ReadAllText(Cache)).Where(a=>a!=null&&AppEntry.Valid(a.Package)&&!string.IsNullOrEmpty(a.Label)).ToList();}
            catch(Exception){Apps.Clear();}
        }
    }
    internal void Refresh(){
        var inv=call("inventory",new{});
        var vm=inv.Obj("instances").Obj(name);
        string id=inv.Obj("volumes").Obj(name+"-os").S("id");
        if(vm!=null&&(!AppEntry.Disk(id)||vm.S("kind")!="android"||(vm.S("iso")!=Iso&&vm.S("iso")!=OSName&&vm.S("iso")!=LegacyName)))throw new InvalidDataException("这个环境与 VioDroid 不兼容，已停止操作。");
        if(Disk!=""&&id!=Disk)throw new InvalidOperationException("环境磁盘已更换，请重新打开 VioDroid。");
        if(vm!=null)mounted=vm.S("iso");
        Disk=id;
        Gpu=vm.S("gpu")=="True";Audio=vm.S("audio")=="True";
        Paused=vm.Obj("run").S("paused")=="True";Monitor=vm.Obj("run").S("monitor");
        string born=vm.Obj("run").S("born");
        if(born!=Birth||born==""){Ready=false;Device=null;StartFailed=false;}
        Birth=born;Online=vm.S("nat")=="True";
    }
    // Only a new environment may be provisioned by the companion installer.
    // Exit status 0 = ready, 2 = pristine, 3 = existing environment needs attention.
    internal int Provision(string iso=null,string qemu=null){
        if(File.Exists(Pending))return 3;
        ReadConfig();
        Refresh();
        if(Disk!="")return IsOS&&File.Exists(SavedIso)&&File.Exists(Bridge.Qemu)?0:3;
        if(File.Exists(Config)||File.Exists(SavedIso)||Birth!="")return 3;
        if(iso==null)return 2;
        if(!Path.IsPathRooted(iso)||!Path.IsPathRooted(qemu)||iso.StartsWith(@"\\")||qemu.StartsWith(@"\\")||
            !string.Equals(Path.GetFileName(iso),Iso,StringComparison.OrdinalIgnoreCase)||
            !string.Equals(Path.GetFileName(qemu),"qemu-system-x86_64.exe",StringComparison.OrdinalIgnoreCase))return 3;
        Configure(iso,qemu,false,new Features());
        return 0;
    }
    internal void Configure(string iso,string qemu,bool nat,Features features=null){
        Refresh();
        if(Birth!="")throw new IOException("请先停止运行环境。");
        if(string.IsNullOrWhiteSpace(iso)||!File.Exists(iso))throw new IOException("请选择 Android 13 的 ISO 文件。");
        if(!File.Exists(qemu)||!Path.IsPathRooted(qemu)||!Path.GetFileName(qemu).Equals("qemu-system-x86_64.exe",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择可信的 qemu-system-x86_64.exe。");
        if(File.Exists(Pending))throw new IOException("请重新打开管理器以恢复上次升级。");
        bool same=Path.GetFullPath(iso).Equals(SavedIso,StringComparison.OrdinalIgnoreCase);
        bool change=!IsOS||!same;
        string staged=SavedIso+"."+Guid.NewGuid().ToString("N")+".stage";
        try{
            if(change)SystemImage.Publish(iso,staged,true);
            if(Disk!="")BeginUpdate(change);
            if(change){
                if(File.Exists(SavedIso)){
                    string copy=File.Exists(Pending)?PreviousPath(ReadUpdate(Pending).S("hash")):null;
                    if(copy!=null&&File.Exists(copy)){
                        if(FileHash(copy)!=FileHash(SavedIso))throw new IOException("升级备份已存在且内容不同，未覆盖。");
                        copy=null;
                    }
                    File.Replace(staged,SavedIso,copy);
                }else File.Move(staged,SavedIso);
                if(!same)BaseImage=Path.GetFullPath(iso);
                else if(File.Exists(SavedIso+".original"))BaseImage=SavedIso+".original";
            }
            Bridge.Qemu=qemu;
            if(features!=null)Options=features;
            if(Disk==""){
                call("instance_create",new{name,kind="android",iso=mounted,cpu=2,memory_mib=3072,data_gib=16});
                Refresh();
            }
            SetOptions(nat,Options.Gpu,Options.Audio);
            var plan=call("instance_plan",new{name});
            if(((System.Collections.IList)plan["missing"]).Count>0)throw new IOException("运行组件不完整，请检查 QEMU 与 Android 镜像。");
            Bridge.Save(Config,new{qemu,source=BaseImage,system=SystemImage.Fingerprint,features=Options});
            if(File.Exists(Pending)){
                var update=ReadUpdate(Pending);
                if(PreviousPath(update.S("hash"))!=null)Bridge.Save(Rollback,update);
                File.Delete(Pending);
            }
            IsOS=true;
        }catch{
            if(File.Exists(Pending))Recover();
            throw;
        }finally{if(File.Exists(staged))File.Delete(staged);}
    }
    internal void Ensure(string expected){
        Refresh();
        if(Disk==""||Disk!=expected)throw new IOException("原运行环境不可用，请在 VioDroid 里重新配置。");
        if(File.Exists(Pending))throw new IOException("需要恢复未完成的升级，请重新打开管理器。");
        if(!IsOS)throw new IOException("请先停止旧环境，进入环境设置生成 VioDroid OS 1.0 R4。原数据盘将保留。");
        if(Paused)Pause(false);
        if(Ready)return;
        if(Birth==""){
            if(!File.Exists(Bridge.Qemu)||!File.Exists(SavedIso))throw new IOException("找不到 QEMU 或镜像。请在环境设置中重新选择文件。");
            call("instance_start",new{name,display="embedded",if_disk_id=Disk});
            Refresh();
        }
        if(Birth=="")throw new IOException("Android 未能启动，请检查 WHP 和 QEMU。");
        StartFailed=true;
        call("android_wait",new{name,timeout=150,if_disk_id=Disk,if_birth=Birth});
        var digest=Exec("sha256sum /system/etc/init/hw/viodroid.dex").Trim();
        if(!digest.StartsWith(SystemImage.DisplayHash+" ",StringComparison.OrdinalIgnoreCase))
            throw new IOException("运行中的 Android 未加载本版显示服务。请停止环境并重新生成 VioDroid OS。");
        Device=AndroidDevice.Read(call("android_info",new{name,if_birth=Birth,if_disk_id=Disk}));
        StartFailed=false;Ready=true;
    }
    internal void Stop(){
        Refresh();
        if(Birth=="")return;
        if(Paused)Pause(false);
        string born=Birth;Exception problem=null;
        try{call("instance_stop",new{name,if_birth=born});}catch(Exception ex){problem=ex;}
        for(int t=0;t<40;t++){
            Refresh();
            if(Birth=="")return;
            if(Birth!=born)throw new IOException("环境已重新启动，已取消退出。");
            Thread.Sleep(500);
        }
        throw new IOException("Android 尚未关机。已保留后台管理，请稍后重试。"+(problem==null?"":problem.Message));
    }
    internal void Catalog(){
        var data=call("app_catalog",new{name,details="icons",if_disk_id=Disk,if_birth=Birth});
        var apps=((System.Collections.IEnumerable)data["apps"]).Cast<Map>().Select(AppEntry.Parse).Where(a=>a!=null).OrderBy(a=>a.Label).ToList();
        Bridge.Save(Cache,apps);Apps=apps;
        CatalogRevision=Guid.NewGuid().ToString("N");
        Bridge.Save(Path.Combine(Bridge.Root,"catalog-index.json"),new{schema=1,disk=Disk,revision=CatalogRevision});
        PruneHistory();
    }
    internal AppEntry Install(Apk apk){
        Ensure(apk.Disk);
        if(!Device.Accepts(apk.Abis))throw new IOException(AndroidDevice.Describe(apk.Abis,Device));
        var result=call("apk_install",new{name,file=Path.GetFileName(apk.PathName),if_disk_id=Disk});
        if(result.S("sha256")!=apk.Digest)throw new InvalidDataException("返回的安装包摘要与预览不一致，请刷新应用列表。");
        Catalog();
        Record(apk.Package,"installed");
        return Apps.FirstOrDefault(a=>a.Package==apk.Package);
    }
    internal static string Preset(double width,double height,string current){
        double ratio=width/Math.Max(1,height);
        if(ratio<(current=="phone"?0.98:0.83))return "phone";
        if(ratio>(current=="desktop"?1.61:1.74)&&width>1050)return "desktop";
        return "tablet";
    }
}
