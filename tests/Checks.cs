using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Map=System.Collections.Generic.Dictionary<string,object>;

static partial class Checks {
    static int count;
    static string root;
    static string id=new string('b',32);
    const string pkg="org.example.notes";
    static void Verify(bool value,string label){
        if(!value)throw new Exception(label);count++;Console.WriteLine("PASS "+label);
    }
    static void Reject(Action fn,string label){
        try{fn();}catch(Exception){Verify(true,label);return;}
        throw new Exception("accepted "+label);
    }
    static Map M(object o){return Bridge.Json.Deserialize<Map>(Bridge.Json.Serialize(o));}
    static byte[] Xml(bool utf8,bool split){
        var strings=new[]{"manifest","package",pkg,"versionName","2.4","application","label","Notes","uses-permission","name","android.permission.CAMERA","split","config.en"};
        using(var buf=new MemoryStream())using(var w=new BinaryWriter(buf)){
            Action<int> u=v=>w.Write((ushort)v);
            Action<int,int> node=(type,len)=>{u(type);u(16);w.Write(len);w.Write(1);w.Write(-1);};
            Action<int> start=i=>{node(0x102,i==0?(split?96:76):56);w.Write(-1);w.Write(i);u(20);u(20);u(i==0?(split?3:2):1);u(0);u(0);u(0);};
            Action<int> attr=i=>{w.Write(-1);w.Write(i);w.Write(i+1);u(8);u(0x300);w.Write(i+1);};
            Action<int> end=i=>{node(0x103,24);w.Write(-1);w.Write(i);};
            u(3);u(8);w.Write(0);u(1);u(28);w.Write(0);w.Write(strings.Length);w.Write(0);
            w.Write(utf8?256:0);w.Write(28+4*strings.Length);w.Write(0);
            int mark=(int)buf.Position;w.Write(new byte[4*strings.Length]);long first=buf.Position;
            for(int i=0;i<strings.Length;i++){
                long last=buf.Position;buf.Position=mark+4*i;w.Write((int)(last-first));buf.Position=last;
                string s=strings[i];
                if(utf8){w.Write((byte)s.Length);w.Write((byte)s.Length);w.Write(Encoding.UTF8.GetBytes(s));w.Write((byte)0);}
                else{u(s.Length);w.Write(Encoding.Unicode.GetBytes(s));u(0);}
            }
            while(buf.Position%4!=0)w.Write((byte)0);
            long at=buf.Position;buf.Position=12;w.Write((int)at-8);buf.Position=at;
            start(0);attr(1);attr(3);if(split)attr(11);
            start(8);attr(9);end(8);start(5);attr(6);end(5);end(0);
            buf.Position=4;w.Write((int)buf.Length);return buf.ToArray();
        }
    }
    static string FileApk(byte[] bytes,bool twice=false){
        var path=Path.Combine(root,Guid.NewGuid().ToString("N")+".apk");
        using(var z=new ZipArchive(File.Create(path),ZipArchiveMode.Create)){
            for(int i=0;i<(twice?2:1);i++)using(var s=z.CreateEntry("AndroidManifest.xml").Open())s.Write(bytes,0,bytes.Length);
            z.CreateEntry("lib/arm64-v8a/demo.so");
        }
        return path;
    }
    static void Shot(Window w,string file){
        w.ShowActivated=false;w.Opacity=0;w.Show();w.UpdateLayout();
        var element=(FrameworkElement)w.Content;
        var image=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(element);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var output=File.Create(Path.Combine(root,file+".png")))encoder.Save(output);
        w.Hide();
    }
    static void Manifest(string samples){
        foreach(bool mode in new[]{true,false}){
            using(var apk=Apk.Stage(FileApk(Xml(mode,false)),id)){
                Verify(apk.Title=="Notes"&&apk.Package==pkg&&apk.Version=="2.4","binary XML "+(mode?"UTF-8":"UTF-16"));
                Verify(apk.Architectures=="arm64-v8a"&&apk.Permissions.Single()=="android.permission.CAMERA","ABI and permission");
                Verify(File.Exists(apk.PathName)&&apk.Digest.Length==64,"staged and hashed");
                if(mode)Shot(new ConfirmApk(apk,false),"apk");
            }
        }
        Reject(()=>Apk.Stage(FileApk(Xml(true,true)),id),"split APK");
        Reject(()=>Apk.Stage(FileApk(Xml(true,false),true),id),"duplicate manifest");
        var bad=Xml(true,false);bad[12]=0xff;bad[13]=0xff;
        Reject(()=>Apk.Stage(FileApk(bad),id),"invalid chunk length");
        Reject(()=>Apk.Stage(FileApk(new byte[32]),id),"invalid binary XML");
        var huge=Path.Combine(root,"huge.apk");
        using(var f=File.Create(huge))f.SetLength(512L*1024*1024+1);
        Reject(()=>Apk.Stage(huge,id),"over 512 MiB");
        File.Delete(huge);
        if(samples!=null){
            foreach(var item in new[]{"base.apk","arm64.apk"})using(var a=Apk.Stage(Path.Combine(samples,item),id)){
                Verify(AppEntry.Valid(a.Package),"existing Android fixture "+item);
                if(item=="arm64.apk")Verify(a.Architectures.Contains("arm64"),"native ABI in APK");
            }
            Reject(()=>Apk.Stage(Path.Combine(samples,"base-config.apk"),id),"real split APK");
        }
        Verify(!Directory.EnumerateFiles(Path.Combine(Bridge.Home,"inbox")).Any(),"cleanup on rejection and cancel");
    }
    // Record only synthetic, guarded test calls. A separate test replays the
    // serialized payloads against the packaged CLI in an empty temporary home.
    static void CaptureGuard(string op,Map args){
        if(!new[]{"android_wait","android_info","guest_exec","app_catalog","app_info","app_stop","app_remove"}.Contains(op))return;
        if(args.S("if_birth")==""||args.S("if_disk_id")!=id)throw new Exception("missing identity for "+op);
        if(args.ContainsKey("confirm")!=(op=="app_remove"))throw new Exception("unexpected confirmation for "+op);
        File.AppendAllText(Path.Combine(root,"guarded.jsonl"),Bridge.Json.Serialize(new{op,args})+Environment.NewLine);
    }
    static void Simulate(string samples){
        bool running=false,wrong=false,oldService=false;
        int starts=0,waits=0;
        string sha="";
        var engine=new Session((op,arg)=>{
            var a=M(arg);CaptureGuard(op,a);switch(op){
                case "inventory":return M(new{instances=new{viodroid=new{kind="android",iso=Session.OSName,run=running?new{born=45}:null}},volumes=new Dictionary<string,object>{{"viodroid-os",new{id}}}});
                case "instance_start":Verify(a.S("if_disk_id")==id&&a.S("display")=="embedded","cold boot guarded by disk");starts++;running=true;break;
                case "android_info":return M(new{sdk="33",abis="x86_64,x86,arm64-v8a",native_bridge="libndk_translation.so"});
                case "android_wait":waits++;break;
                case "apk_install":Verify(a.S("if_disk_id")==id&&File.Exists(Path.Combine(Bridge.Home,"inbox",a.S("file"))),"install uses isolated inbox");return M(new{sha256=sha});
                case "app_catalog":return M(new{apps=new[]{new{package=pkg,label="Notes",system=false,launchable=true},new{package="com.android.launcher3",label="Desktop",system=true,launchable=true}}});
                case "guest_exec":
                    var cmd=a.S("command");
                    if(cmd.StartsWith("sha256sum "))return M(new{code=0,stdout=(oldService?"bad":SystemImage.DisplayHash)+"  /system/etc/init/hw/viodroid.dex"});
                    if(cmd.StartsWith("pm has-feature"))return M(new{code=0,stdout="true\nDisplay: mDisplayId=0\nDisplay: mDisplayId=12"});
                    if(cmd.StartsWith("cmd package resolve-activity"))return M(new{code=0,stdout=pkg+"/.Main"});
                    if(cmd.StartsWith("am start")){Verify(cmd.Contains("--display 12 --windowingMode 1")&&cmd.EndsWith("-n '"+pkg+"/.Main'"),"explicit launch bound to requested display");return M(new{code=0,stdout="Starting: Intent"});}
                    if(cmd.StartsWith("dumpsys window displays"))return M(new{code=0,stdout=""});
                    if(cmd.StartsWith("dumpsys activity"))return M(new{code=0,stdout="Display #12 (activities from top to bottom):\n  topResumedActivity=ActivityRecord{a u0 "+(wrong?"com.android.launcher3":pkg)+"/.Main t8}"});
                    throw new Exception("unexpected Android command");
                case "instance_stop":Verify(a.S("if_birth")=="45","shutdown guarded by birth token");running=false;break;
                default:throw new Exception("unexpected "+op);
            }
            return new Map();
        });
        Bridge.Qemu=Path.Combine(root,"qemu-system-x86_64.exe");
        File.WriteAllText(Bridge.Qemu,"offline test placeholder, never executed");
        Directory.CreateDirectory(Path.GetDirectoryName(engine.SavedIso));File.WriteAllText(engine.SavedIso,"test");
        engine.Load();engine.IsOS=true;
        using(var apk=Apk.Stage(FileApk(Xml(true,false)),id)){
            sha="wrong";Reject(()=>engine.Install(apk),"mismatched transfer hash");
            sha=apk.Digest;var app=engine.Install(apk);
            Verify(engine.Apps.Count==1&&app.Package==pkg&&app.Launchable,"catalog excludes system launcher");
            string link=Desktop.Shortcut(root,app,id);
            Verify(link==Desktop.Shortcut(root,app,id),"idempotent shortcut");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic l=shell.CreateShortcut(link);
            Verify(l.Arguments=="--open "+pkg+" "+id&&l.TargetPath==Desktop.Exe,"shortcut activation parameters");
            Verify(Directory.GetFiles(Path.Combine(Bridge.Root,"icons",id),"*.ico").Length==1,"separate branded icon file");
#if MANAGED
            var offline=new Session((op,a)=>{
                if(op!="inventory")throw new Exception("offline shortcut must not start Android");
                return new Map{{"instances",new Map{{"viodroid",new Map{{"kind","android"},{"iso",Session.OSName}}}}},
                    {"volumes",new Map{{"viodroid-os",new Map{{"id",id}}}}}};
            });
            var saved=Bridge.Root;
            Bridge.Root=Path.Combine(saved,"desktop-fixture");
            Bridge.Save(Path.Combine(Bridge.Root,"apps-"+id+".json"),new[]{new AppEntry{Package=pkg,Label="笔记",Launchable=true}});
            Verify(offline.Provision()==3,"automatic setup cannot overwrite an existing disk");
            var clean=new Session((op,a)=>{if(op!="inventory")throw new Exception("unexpected write");return new Map();});
            Verify(clean.Provision()==2&&clean.Provision("other.iso","other.exe")==3,"fresh setup detection and invalid media rejection");
            Verify(offline.OfflineShortcut(pkg,new string('c',32))=="stale-disk","reject stale shortcut before reading catalog");
            Verify(offline.OfflineShortcut("org.unknown.app",id)=="not-found","offline shortcut rejects unknown application");
            Verify(offline.OfflineShortcut(pkg,id)=="accepted"&&offline.OfflineShortcut(pkg,id)=="accepted","offline shortcut refreshes in place");
            var links=Directory.GetFiles(Desktop.Folder,"*.lnk");
            Verify(links.Length==1&&shell.CreateShortcut(links[0]).Arguments=="--open "+pkg+" "+id,"verified offline desktop link");
            using(var child=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(links[0]){
                UseShellExecute=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden})){
                Verify(child!=null&&child.WaitForExit(8000)&&child.ExitCode==42,"Windows shell activates actual desktop link with correct arguments and working directory");
            }
            var other=Desktop.Shortcut(Desktop.Folder,new AppEntry{Package="org.example.other",Label="笔记",Launchable=true},id);
            Verify(links[0]!=other&&File.Exists(links[0])&&File.Exists(other),"same label does not overwrite another shortcut");
            Desktop.RemoveOwned(Desktop.Folder,pkg,id);
            Verify(!File.Exists(links[0])&&File.Exists(other),"delete only matching shortcut");
            Bridge.Root=saved;
#endif
        }
        engine.Prepare(pkg,id);engine.StartOn(pkg,12);engine.Prepare(pkg,id);
        LaunchChecks();
        Verify(starts==1&&waits==1,"warm reuse without new guest");Reject(()=>engine.StartOn(pkg,0),"refuse default display");
        wrong=true;Reject(()=>engine.StartOn(pkg,12),"unconfirmed foreground hidden");
        Reject(()=>engine.Prepare(pkg,new string('c',32)),"stale shortcut");
        Verify(AppWindow.Allowed(pkg,pkg)&&!AppWindow.Allowed("com.android.launcher3",pkg)&&AppWindow.Allowed("com.android.permissioncontroller",pkg),"foreground gate");
        Verify(Session.Preset(450,810,"")=="phone"&&Session.Preset(900,590,"")=="tablet"&&Session.Preset(1600,850,"")=="desktop","portrait tablet desktop presets");
        Verify(Session.Preset(890,1000,"phone")=="phone"&&Session.Preset(890,1000,"tablet")=="tablet","resize hysteresis");
        int x,y;Verify(Viewer.MapPoint(new Point(450,300),900,600,1280,800,false,out x,out y)&&x==16384&&y==16384,"scaled pointer center");
        Verify(!Viewer.MapPoint(new Point(1,599),900,600,720,1280,false,out x,out y),"letterbox ignored");
        Verify(Program.Valid(new[]{"--open",pkg,id})&&!Program.Valid(new[]{"--open","com.x;whoami",id})&&!Program.Valid(new[]{"--install","bad.exe"}),"activation validation");
        Verify(Program.Valid(new[]{"--start"})&&Program.Valid(new[]{"--stop"})&&!Program.Valid(new[]{"--stop","now"})&&!Program.Valid(new[]{"--exec"}),"bounded Violet lifecycle requests");
        Verify(Bridge.Json.Deserialize<Map>(File.ReadAllText(Path.Combine(Bridge.Root,"catalog-index.json"))).S("disk")==id,"Violet catalog points at current disk");
        var cached=new Session((op,arg)=>M(new{instances=new{viodroid=new{kind="android",iso=Session.OSName}},volumes=new Dictionary<string,object>{{"viodroid-os",new{id}}}}));
        cached.Load();Verify(cached.Apps.Single().Package==pkg,"offline app cache");
        if(samples!=null){
            var catalog=Directory.GetFiles(Path.Combine(samples,"home","catalog"),"*.json").First();
            var apps=(System.Collections.IEnumerable)Bridge.Json.Deserialize<Map>(File.ReadAllText(catalog))["apps"];
            engine.Apps=apps.Cast<Map>().Select(AppEntry.Parse).Where(a=>a!=null&&new[]{"com.amaze.filemanager","com.termux","net.sourceforge.opencamera"}.Contains(a.Package)).ToList();
            Verify(engine.Apps.Count==3,"three test icon fixtures");
        }
        var home=new Dashboard(engine);Shot(home,"apps");
        engine.Ready=false;oldService=true;
        Reject(()=>engine.Ensure(id),"wrong running guest service digest");
        Verify(!engine.Ready&&engine.StartFailed,"failed service check cannot report ready");
        engine.Stop();Verify(engine.Birth==""&&!engine.Ready,"clean stop");
        var empty=new Session((o,a)=>new Map());Shot(new Dashboard(empty),"welcome");
        Shot(new Setup(empty,true),"setup");
    }
    static void Offline(string samples){
        Bridge.Root=Path.Combine(root,"offline");
        Bridge.CheckEngine();
        var engine=new Session((op,arg)=>{
            if(!new[]{"inventory","instance_create","instance_plan","android_network","instance_settings"}.Contains(op))throw new Exception("unexpected live command");
            return Bridge.Call(op,arg);
        });
        engine.Load();Verify(engine.Disk==""&&engine.Apps.Count==0,"real CLI isolated empty environment");
        Reject(()=>engine.Configure(Path.Combine(root,"qemu-system-x86_64.exe"),Bridge.Qemu,false),"invalid image rejected before provisioning");
        Verify(engine.Disk=="","no disk on bad image");
        if(samples==null)return;
        var iso=Path.Combine(samples,"home","images",Session.Iso);
        engine.Configure(iso,Bridge.Qemu,true,new Features{Gpu=true,Audio=true,Clipboard=true,Notify=true});
        Verify(AppEntry.Disk(engine.Disk)&&engine.Online&&engine.Birth=="","verified original Bliss ISO and provisioned private disk without boot");
        var plan=Bridge.Call("instance_plan",new{name=Bridge.Machine});
        var args=Bridge.Json.Serialize(plan["args"]);
        Verify(args.Contains("whpx")&&args.Contains("violetagent")&&args.Contains("violetvideo")&&args.Contains("e1000")&&args.Contains("3072"),"WHPX agent display and opt-in NAT plan");
        Verify(new FileInfo(Path.Combine(Bridge.Home,"disks",engine.Disk+".raw")).Length==16L*1024*1024*1024,"sparse 16 GiB private disk");
        Verify(engine.IsOS&&engine.Gpu&&engine.Audio&&args.Contains("virtio-vga-gl")&&args.Contains("dsound"),"VioDroid OS GPU and audio plan");
        var reloaded=new Session(Bridge.Call);reloaded.Load();
        Verify(reloaded.Disk==engine.Disk&&reloaded.IsOS&&reloaded.Options.Notify&&reloaded.Options.Clipboard,"OS feature settings persisted");
        File.WriteAllText(Path.Combine(root,"image-path.txt"),engine.SavedIso);
        File.Delete(Path.Combine(Bridge.Home,"disks",engine.Disk+".raw"));
        string generated=engine.SavedIso;
        Bridge.Root=Path.Combine(root,"upgrade");
        string legacy=Path.Combine(Bridge.Home,"images",Session.Iso);
        Directory.CreateDirectory(Path.GetDirectoryName(legacy));
        File.Copy(iso,legacy);
        Bridge.Save(Path.Combine(Bridge.Root,"runtime.json"),new{qemu=Bridge.Qemu});
        Bridge.Call("instance_create",new{name=Bridge.Machine,kind="android",iso=Session.Iso,cpu=2,memory_mib=3072,data_gib=16});
        var previous=new Session(Bridge.Call);previous.Load();
        string originalId=previous.Disk,diskPath=Path.Combine(Bridge.Home,"disks",originalId+".raw");
        Verify(AppEntry.Disk(originalId)&&!previous.IsOS&&previous.SavedIso==legacy,"recognized 0.1 installation");
        string marker;
        using(var f=File.OpenRead(diskPath))marker=BitConverter.ToString(new BinaryReader(f).ReadBytes(512));
        previous.Configure(legacy,Bridge.Qemu,false);
        var updated=new Session(Bridge.Call);updated.Load();
        using(var f=File.OpenRead(diskPath))Verify(updated.Disk==originalId&&updated.IsOS&&marker==BitConverter.ToString(new BinaryReader(f).ReadBytes(512)),"upgrade retains disk ID and original disk marker");
        using(var f=File.OpenRead(legacy+".original"))Verify(Bridge.Hash(f)==SystemImage.BaseHash,"upgrade preserves original ISO");
        using(var f=File.OpenRead(legacy))using(var built=File.OpenRead(generated))
            Verify(Bridge.Hash(f)==SystemImage.ImageHash&&Bridge.Hash(built)==SystemImage.ImageHash,"new and upgraded OS images match release digest");
        updated.UndoUpgrade();
        Verify(!updated.IsOS&&!updated.CanRollback&&updated.Disk==originalId&&Session.FileHash(legacy)==SystemImage.BaseHash,"0.1 rollback restores boot image and keeps data disk");
        File.Delete(legacy);File.Delete(legacy+".original");File.Delete(diskPath);
    }
    [STAThread] public static int Main(string[] args){
        try{
#if MANAGED
            if(args.Length==3&&args[0]=="--open")
                return Program.Valid(args)&&args[1]==pkg&&args[2]==id&&string.Equals(Environment.CurrentDirectory.TrimEnd('\\'),Bridge.Bin.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)?42:43;
#endif
            if(args.Length==2&&args[0]=="--test-contract")return Client(args[1]);
#if !MANAGED
            if(args.Length==3&&args[0]=="--isolated-boot")return Boot(args[1],args[2]);
#endif
            if(args.Length==2&&args[0]=="--test-activation"){
                Program.Forward(args[1],new[]{"--open",pkg,id});
                Program.Forward(args[1],new[]{"--open","bad command",id});
                Program.Forward(args[1],new[]{"--install",@"C:\Apps\应用 1.apk"});
                return 0;
            }

            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
            Bridge.Root=Path.Combine(root,"simulation");
            string samples=args.Length>1?args[1]:null;
            Manifest(samples);Simulate(samples);RotationChecks();PlacementChecks();View();Release();
            for(int i=0;i<5;i++)Ipc();
#if MANAGED
            string previous=args.Length==3?Session.FileHash(args[2]):"";
            bool initial=previous==SystemImage.InitialHash||previous==SystemImage.R2Hash||previous==SystemImage.R3Hash||previous==SystemImage.R4Hash;
            Journal(args.Length==3&&!initial?args[2]:null);
            if(initial)Migrate10(args[2]);
#else
            Offline(samples);
            if(args.Length==3)Migrate05(args[2]);
#endif
            Console.WriteLine("Passed "+count);app.Shutdown();return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
