using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using Map=System.Collections.Generic.Dictionary<string,object>;

static partial class Checks {
    static void LaunchChecks(){
        Verify(Session.LauncherComponent(pkg,"priority=0\n"+pkg+"/.Outer$Launcher\n")==pkg+"/.Outer$Launcher","activity alias and inner class accepted");
        Verify(Session.LauncherComponent(pkg,"org.fake.actor/.Main")==null&&Session.LauncherComponent(pkg,pkg+"/.Main'; id #")==null,"reject foreign or unsafe component");
        Verify(Session.StartProblem("Error: Activity not started, unable to resolve Intent","0").Contains("入口"),"unresolved component classified");
        Verify(Session.StartProblem("java.lang.SecurityException: Permission Denial","1").Contains("拒绝"),"permission failure classified");
        Verify(Session.StartProblem("Starting: Intent { cmp=org.example/.ExceptionView }","0")==null,"component names cannot masquerade as errors");
        string output="Display #14 (activities)\n  mFocusedApp=ActivityRecord{1 u0 org.other.app/.Home}\n  mResumedActivity: ActivityRecord{2 u0 "+pkg+"/.Main}\nDisplay #0 (activities)\n  topResumedActivity=ActivityRecord{3 u0 org.default.app/.Main}";
        var map=Session.ParseTasks(output);
        Verify(map.Count==1&&map[14]==pkg,"resumed beats stale focus, no global screen leakage");
        string focus="Display: mDisplayId=14 rootTasks=1\n mCurrentFocus=Window{3 u0 "+pkg+"/.Main}";
        Verify(Session.ParseTasks(focus)[14]==pkg,"per-display WindowManager fallback");
        string sheet="com.android.permissioncontroller";
        string stack="Display #14 (activities)\n * Hist  #1: ActivityRecord{a u0 "+sheet+"/.Grant t20}\n * Hist  #0: ActivityRecord{b u0 "+pkg+"/.Main t20}";
        Verify(Session.SystemPageOver(stack,14,pkg,sheet),"first-run permission sheet belongs to requested task");
        Verify(!Session.SystemPageOver(stack,12,pkg,sheet)&&!Session.SystemPageOver(stack.Replace("Main t20","Main t7"),14,pkg,sheet),"permission sheet cannot authorize unrelated task");
        Verify(Session.StartProblem("Error: Activity not started, unknown error code 102","0").Contains("102"),"keep Android error code");
        string result="Warning: Activity not started, intent has been delivered to currently running top-most instance.";
        int starts=0,reads=0;
        var s=new Session((op,a)=>{
            var args=M(a);
            if(op!="guest_exec"||args.S("if_disk_id")!=id||args.S("if_birth")!="45")throw new Exception("unguarded launch");
            string cmd=args.S("command");
            if(cmd.StartsWith("pm has-feature"))return M(new{code=0,stdout="true\nDisplay: mDisplayId=0\nDisplay: mDisplayId=12"});
            if(cmd.StartsWith("cmd package resolve"))return M(new{code=0,stdout="No activity found"});
            if(cmd.StartsWith("am start")){
                starts++;Verify(cmd.EndsWith("-p "+pkg)&&!cmd.Contains(" -W "),"package fallback without blocking -W");
                return M(new{code=0,stdout=result});
            }
            if(cmd.StartsWith("dumpsys activity")){reads++;return M(new{code=0,stdout=reads>1?output:""});}
            if(cmd.StartsWith("dumpsys window windows"))return M(new{code=0,stdout=""});
            if(cmd.StartsWith("dumpsys window"))return M(new{code=0,stdout=focus});
            throw new Exception(cmd);
        }){Disk=id,Birth="45"};
        s.StartOn(pkg,14);
        Verify(starts==1&&reads==2,"delayed focus confirmed without launching twice");
        result="Status: timeout";s.StartOn(pkg,14);
        Verify(starts==2,"verified target task outweighs wait status");
        result="Status: ok";Reject(()=>s.StartOn(pkg,11),"success text alone never trusts other display");
        s.Gpu=true;Reject(()=>s.StartPrimary(pkg),"no RFB on VirGL");
        s.Gpu=false;s.StartPrimary(pkg);
        Verify(starts==4,"explicit primary launch uses only one additional request");
        int attempts=0;
        var pending=new Session((op,a)=>{
            var cmd=M(a).S("command");
            if(cmd.StartsWith("cmd package"))return M(new{code=0,stdout=pkg+"/.Main"});
            if(cmd.StartsWith("am start")){
                attempts++;
                if(attempts==1)return M(new{code=1,stderr="Invalid display 14"});
                if(attempts==2)return M(new{code=1,stdout="Error type 3"});
                if(!cmd.EndsWith("-p "+pkg))throw new Exception(cmd);
                return M(new{code=0,stdout="Starting: Intent"});
            }
            if(cmd.StartsWith("dumpsys activity"))return M(new{code=0,stdout=output});
            if(cmd.StartsWith("dumpsys window"))return M(new{code=0,stdout=focus.Replace("mDisplayId=14","mDisplayId=17")});
            throw new Exception(cmd);
        }){Disk=id,Birth="45"};
        pending.StartOn(pkg,14);
        Verify(attempts==3,"retry only explicit missing display and unresolved alias");
        var mixed=pending.WatchDisplays(new Dictionary<int,string>{{14,pkg},{17,pkg}});
        Verify(mixed.Count==2&&mixed[17]==ScreenState.Owned&&mixed[14]==ScreenState.Owned,"partial display list supplemented per window");
        var app=new AppEntry{Package=pkg,Label="Notes",Launchable=true};
        s.Apps.Add(app);s.SetCompatibility(pkg,true);s.Record(pkg,"primary-requested");s.ReadHistory();
        Verify(s.UsesPrimary(pkg)&&!s.UsesPrimary("org.other.app"),"primary preference saved for just this app");
        s.SetCompatibility(pkg,false);s.ReadHistory();
        Verify(!s.UsesPrimary(pkg),"primary preference can be revoked");
        Shot(new LaunchChoice("Notes","未在指定的显示屏上看到应用进入前台（屏幕 12）。"),"compatibility");
    }
    static void LoginChecks(){
        string path=@"C:\Program Files\蓝色 应用\VioDroid.exe";
        string cmd=VioStartup.Change(null,path,true);
        Verify(cmd=="\""+path+"\" --autostart"&&VioStartup.Same(cmd,path),"quoted Unicode login command");
        Verify(VioStartup.Change(cmd,path,true)==cmd&&VioStartup.Change(cmd,path,false)==null,"idempotent login and removal");
        Verify(VioStartup.Change("other",path,false)=="other","unrelated startup entry preserved");
        Reject(()=>VioStartup.Change("other",path,true),"unrelated startup entry protected");
        Reject(()=>VioStartup.Command(@"\\server\apps\VioDroid.exe"),"remote executable rejected");
        Verify(Program.Login(new[]{"--autostart"})&&!Program.Valid(new[]{"--autostart"})&&!Program.Login(new[]{"--autostart","other"}),"login only on first launch, no forwarded login");
        Verify(VioContract.Validate(VioContract.Request.Make("startup-on","bad.path",null))=="invalid","no file argument on startup request");
        var s=new Session((op,a)=>{throw new Exception("unexpected engine");});
        Verify(!Dashboard.WarmAtLogin(s),"unconfigured login stays in tray");
        s.Disk=id;s.IsOS=true;
        Verify(Dashboard.WarmAtLogin(s),"configured login warms Android");
        s.Birth="42";Verify(!Dashboard.WarmAtLogin(s),"login never starts a duplicate environment");
        foreach(int size in new[]{16,20,24,32,48}){
            using(var file=typeof(Dashboard).Assembly.GetManifestResourceStream("TrayIcon"))
            using(var ico=new System.Drawing.Icon(file,size,size))
            using(var bmp=ico.ToBitmap()){
                int blue=0;
                for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                    var color=bmp.GetPixel(x,y);
                    if(color.A>128&&color.B>color.R+60&&color.B>color.G)blue++;
                }
                Verify(bmp.Width==size&&blue>size*size/4,"blue tray icon "+size+"px");
            }
        }
#if MANAGED
        Verify(VioStartup.Simulated==null,"startup defaults off");
        VioStartup.Set(Dashboard.LoginPath,true);
        var host=new Dashboard(s);
        Verify(host.RefreshLogin()==true,"manager reads enabled startup");
        Shot(host,"login");
        VioStartup.Set(Dashboard.LoginPath,false);
        Verify(host.RefreshLogin()==false,"manager reflects disabled startup");
#endif
    }
    static void Contract(){
        LoginChecks();
        var r=VioContract.Request.Make("status");r.protocol=2;
        Verify(VioContract.Validate(r)=="version","unsupported host protocol rejected");
        Verify(VioContract.Validate(VioContract.Request.Make("open",pkg,id))==null,"valid v1 app request");
        Verify(VioContract.Validate(VioContract.Request.Make("open","com.test;id",id))=="invalid","malformed package rejected");
        Verify(VioContract.Validate(VioContract.Request.Make("install-picker","arbitrary.apk",null))=="invalid","no path injection through picker");
        Verify(VioContract.Validate(VioContract.Request.Make("guest_exec"))=="invalid","no guest commands on host API");
        var manager=new Dashboard(new Session((op,args)=>{throw new Exception("unexpected CLI");}));
        string channel="vd-contract-"+Guid.NewGuid().ToString("N");
        int countCalls=0;
        var server=new Thread(()=>VioContract.Serve(channel,()=>countCalls<2,q=>{
            countCalls++;return new VioContract.Reply{state="stopped",code="ok",version="1.0.0-dev",disk=id};
        })){IsBackground=true};server.Start();
        using(var child=Process.Start(new ProcessStartInfo(Desktop.Exe,"--test-contract "+channel){UseShellExecute=false,CreateNoWindow=true})){
            Verify(child.WaitForExit(12000)&&child.ExitCode==0&&server.Join(3500)&&countCalls==2,"duplex v1 Windows pipe, correlated retries and rejection");
        }
        Verify(manager.Handle(VioContract.Request.Make("status")).state=="loading","status does not boot Android");
        Verify(manager.Handle(VioContract.Request.Make("start")).code=="busy","startup race refused");
        Verify(manager.Handle(VioContract.Request.Make("delete")).code=="invalid","manager validates actions again");
    }
    static int Client(string channel){
        foreach(string op in new[]{"status","guest_exec","show"}){
            var q=VioContract.Request.Make(op);
            var r=VioContract.Send(q,channel,3000);
            if(r==null||r.id!=q.id||r.protocol!=1||r.code!=(op=="guest_exec"?"invalid":"ok"))return 3;
        }
        return 0;
    }
    static void Release(){
        var native=AndroidDevice.Read(M(new{sdk="33",abis="x86_64,x86",native_bridge="0"}));
        var partial=AndroidDevice.Read(M(new{sdk="33",abis="x86_64,armeabi-v7a",native_bridge="libndk_translation.so"}));
        Verify(native.Accepts(new string[0])&&native.Accepts(new[]{"x86","arm64-v8a"}),"Java-only and universal packages");
        Verify(!native.Accepts(new[]{"arm64-v8a"})&&!native.Accepts(new[]{"unknown"}),"no unsupported translation promise");
        Verify(partial.Accepts(new[]{"armeabi-v7a"})&&!partial.Accepts(new[]{"arm64-v8a"}),"ARM bridge honors bitness");
        Reject(()=>AndroidDevice.Read(M(new{sdk="32",abis="x86_64"})),"wrong guest version");
        bool removed=false;
        var s=new Session((op,args)=>{
            var a=M(args);
            if(op=="inventory")return M(new{instances=new{viodroid=new{kind="android",iso=Session.OSName,run=new{born=42}}},volumes=new Dictionary<string,object>{{"viodroid-os",new{id}}}});
            CaptureGuard(op,a);
            if(a.S("if_birth")!="42"||a.S("if_disk_id")!=id)throw new Exception("missing identity");
            if(op=="app_catalog")return M(new{apps=removed?new object[0]:new object[]{new{package=pkg,label="Notes",system=false,launchable=true}}});
            if(op=="app_info")return M(new{primary_abi="x86_64",version="2.4",target_sdk="33",process_running=true});
            if(op=="app_remove"&&a.S("confirm")==pkg){removed=true;return M(new{});}
            if(op=="app_stop")return M(new{});
            throw new Exception(op);
        });
        s.Load();s.IsOS=true;s.Ready=true;s.Device=native;s.Catalog();
        s.Record(pkg,"display-confirmed");s.ReadHistory();
        Verify(s.History[pkg].State=="display-confirmed","per-disk history reloaded");
        var app=s.Apps.Single();var details=s.AppOperation("app_info",pkg,id);
        Shot(new AppDetails(app,details,s.History[pkg]),"details");
        var report=new AppResult{State="primary-requested",Updated="2026-12-08 13:26:06Z",Reason="独立显示中断（接收像素，通道提前关闭）",Evidence="屏幕 2 · 720×1280 · 接收像素 · RGBX · 服务码 -11 · 完整帧 0 · 空响应 0 · 字节 123/3686400 · 行距 2880 · 可见任务 未列出此屏 · 已显示活动 无 · 已显示 0 帧 · 暂停期间收到 0 帧"};
        Shot(new AppDetails(app,details,report),"diagnostics");
        Shot(new RuntimeDetails(s),"system");
        Verify(details.S("version")=="2.4","app details bound to process and disk");
        Reject(()=>s.AppOperation("app_remove",pkg,new string('a',32)),"stale disk cannot uninstall");
        Reject(()=>s.AppOperation("app_remove","com.android.settings",id),"system app protected by fresh catalog");
        using(var apk=Apk.Stage(FileApk(Xml(true,false)),id))Reject(()=>s.Install(apk),"incompatible ARM install prevented");
        s.AppOperation("app_stop",pkg,id);
        Verify(!removed,"force-stop preserves application");
        string link=Desktop.Shortcut(root,app,id);
        Desktop.RemoveOwned(root,pkg,new string('a',32));Verify(File.Exists(link),"foreign shortcut preserved");
        s.AppOperation("app_remove",pkg,id);
        Verify(removed&&s.History.Count==0&&s.Apps.Count==0,"confirmed uninstall invalidates history and cache");
        Desktop.RemoveOwned(root,pkg,id);
        Verify(!File.Exists(link),"only recorded and verified shortcut removed");
        Contract();
    }
    static void Journal(string legacy){
        Bridge.Root=Path.Combine(root,"journal");
        string file=Path.Combine(Bridge.Home,"images",Session.LegacyName);
        Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,"placeholder");
        bool online=false,fail=false;
        Func<string,object,Map> state=(op,input)=>{
            var a=M(input);
            if(op=="inventory")return M(new{instances=new{viodroid=new{kind="android",iso=Session.LegacyName,nat=online}},volumes=new Dictionary<string,object>{{"viodroid-os",new{id}}}});
            if(op=="instance_settings"&&a.S("if_disk_id")==id){online=a.S("network")=="nat";return new Map();}
            if(op=="instance_plan"&&fail)throw new IOException("injected plan failure");
            throw new Exception(op);
        };
        var s=new Session(state);
        Bridge.Save(s.Config,new{qemu=Bridge.Qemu,system=SystemImage.Fingerprint,features=new Features{Notify=true}});
        s.Load();fail=true;
        Reject(()=>s.Configure(file,Bridge.Qemu,true,new Features{Notify=false}),"plan fault injected without starting engine");
        Verify(!online&&s.Options.Notify&&!File.Exists(s.Pending),"settings journal restores old network and options");
        var record=new{disk=id,mounted=Session.LegacyName,hash=SystemImage.LegacyHash,config=new{qemu=Bridge.Qemu,system="old"},nat=false,gpu=false,audio=false};
        Bridge.Save(s.Pending,new{disk=new string('c',32),mounted=Session.LegacyName,config=new{}});
        Reject(()=>new Session(state).Load(),"recovery refuses stale disk");
        Bridge.Save(s.Pending,record);
        File.WriteAllText(file+".v05","invalid");
        Reject(()=>new Session(state).Load(),"failed backup digest stops restore");
        Verify(File.ReadAllText(file)=="placeholder"&&File.Exists(s.Pending),"rejected recovery keeps both files");
        if(legacy==null)return;
        File.Copy(legacy,file+".v05",true);
        var restored=new Session(state);restored.Load();
        Verify(!restored.IsOS&&restored.Disk==id&&!File.Exists(s.Pending)&&Session.FileHash(file)==SystemImage.LegacyHash,"interrupted 0.5 rollback restores real image under simulated inventory");
        Bridge.Save(s.Pending,record);
        new Session(state).Load();
        Verify(!File.Exists(s.Pending),"crash after image replacement is idempotent");
        File.Delete(file);
    }
    static void Migrate10(string initial){
        string digest=Session.FileHash(initial);
        string suffix=digest==SystemImage.R4Hash?".v10r4":digest==SystemImage.R3Hash?".v10r3":digest==SystemImage.R2Hash?".v10r2":".v10";
        Bridge.Root=Path.Combine(root,"upgrade10");
        string iso=Path.Combine(Bridge.Home,"images",Session.OSName);
        Directory.CreateDirectory(Path.GetDirectoryName(iso));File.Copy(initial,iso);
        Bridge.Save(Path.Combine(Bridge.Root,"runtime.json"),new{qemu=Bridge.Qemu,system="initial",features=new Features{Notify=true}});
        Func<string,object,Map> mock=(op,arg)=>{
            if(op=="inventory")return M(new{instances=new{viodroid=new{kind="android",iso=Session.OSName,nat=false}},volumes=new Dictionary<string,object>{{"viodroid-os",new{id}}}});
            if(op=="instance_settings"&&M(arg).S("if_disk_id")==id)return new Map();
            if(op=="instance_plan")return M(new{missing=new string[0]});
            throw new Exception(op);
        };
        var vm=new Session(mock);vm.Load();
        Verify(!vm.IsOS&&vm.Options.Notify&&vm.SavedIso==iso,"prior OS image selected for upgrade");
        vm.Configure(iso,Bridge.Qemu,false);
        var updated=new Session(mock);updated.Load();
        Verify(updated.IsOS&&updated.Disk==id&&updated.Options.Notify&&updated.CanRollback&&Session.FileHash(iso)==SystemImage.ImageHash,"upgrade to R5 real ISO and settings with unchanged mock disk ID");
        Verify(Session.FileHash(iso+suffix)==digest,"retain verified prior OS backup");
        updated.UndoUpgrade();
        Verify(!updated.IsOS&&updated.Disk==id&&Session.FileHash(iso)==digest&&!File.Exists(updated.Pending),"rollback restores original ISO");
        File.Delete(iso);
    }
    static void Migrate05(string legacy){
        Bridge.Root=Path.Combine(root,"upgrade05");
        string iso=Path.Combine(Bridge.Home,"images",Session.LegacyName);
        Directory.CreateDirectory(Path.GetDirectoryName(iso));File.Copy(legacy,iso);
        Bridge.Save(Path.Combine(Bridge.Root,"runtime.json"),new{qemu=Bridge.Qemu,system="old",features=new Features{Notify=true}});
        Bridge.Call("instance_create",new{name=Bridge.Machine,kind="android",iso=Session.LegacyName,cpu=2,memory_mib=3072,data_gib=16});
        var s=new Session(Bridge.Call);s.Load();string key=s.Disk;
        Verify(AppEntry.Disk(key)&&!s.IsOS&&s.Options.Notify,"0.5 installation recognized without base ISO");
        s.Configure(iso,Bridge.Qemu,true,new Features{Notify=false});
        Verify(s.IsOS&&s.Disk==key&&s.CanRollback&&Session.FileHash(iso)==SystemImage.ImageHash,"0.5 to 1.0 in-place migration");
        var fail=new Session((op,args)=>{if(op=="instance_plan")throw new IOException("injected plan failure");return Bridge.Call(op,args);});
        fail.Load();Reject(()=>fail.Configure(iso,Bridge.Qemu,false,new Features{Gpu=true}),"injected settings failure");
        Verify(fail.Online&&!fail.Gpu&&fail.CanRollback&&!File.Exists(fail.Pending),"failed settings restored previous network and GPU");
        File.Move(s.Rollback,s.Pending);
        var restored=new Session(Bridge.Call);restored.Load();
        Verify(!restored.IsOS&&restored.Options.Notify&&Session.FileHash(iso)==SystemImage.LegacyHash&&restored.Disk==key,"interrupted rollback recovered on next load");
        Verify(!File.Exists(s.Pending)&&!File.Exists(s.Rollback),"rollback journal consumed");
        Bridge.Save(s.Pending,new{disk=new string('0',32),mounted=Session.LegacyName,config=new{}});
        Reject(()=>new Session(Bridge.Call).Load(),"stale recovery record cannot modify a new disk");
        File.Delete(iso);File.Delete(Path.Combine(Bridge.Home,"disks",key+".raw"));
    }
}
