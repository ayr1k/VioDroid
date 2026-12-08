using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.1.8.0")]
[assembly: AssemblyInformationalVersion("1.1.8")]
[assembly: AssemblyProduct("VioDroid")]
[assembly: AssemblyTitle("VioDroid")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

static class Desktop {
    internal static string Exe {get{return Assembly.GetExecutingAssembly().Location;}}
    internal static readonly BitmapSource Logo=LoadLogo();
    static BitmapSource LoadLogo(){
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("Brand")){
            var icon=new BitmapImage();icon.BeginInit();icon.StreamSource=input;icon.CacheOption=BitmapCacheOption.OnLoad;icon.DecodePixelWidth=160;icon.EndInit();icon.Freeze();return icon;
        }
    }
    static BitmapSource Decode(string png){
        if(string.IsNullOrEmpty(png)||png.Length>32768)return null;
        try{
            byte[] data=Convert.FromBase64String(png);
            byte[] head={137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82,0,0,0,72,0,0,0,72};
            if(!data.Take(head.Length).SequenceEqual(head))return null;
            using(var ms=new MemoryStream(data)){
                var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=ms;img.EndInit();img.Freeze();return img;
            }
        }catch(Exception){return null;}
    }
    internal static BitmapSource Icon(AppEntry app,bool badge){
        var v=new DrawingVisual();
        using(var dc=v.RenderOpen()){
            var img=Decode(app.Icon);
            if(img!=null)dc.DrawImage(img,new Rect(0,0,92,92));
            else{
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(16,105,218)),null,new Rect(1,1,90,90),21,21);
                var text=new FormattedText(System.Globalization.StringInfo.GetNextTextElement(app.Label).ToUpperInvariant(),
                    System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),45,Brushes.White,1.0);
                dc.DrawText(text,new Point(46-text.Width/2,45-text.Height/2));
            }
            if(badge){
                dc.DrawEllipse(Brushes.White,null,new Point(78,78),18,18);
                dc.DrawImage(Logo,new Rect(64,64,28,28));
            }
        }
        var output=new RenderTargetBitmap(96,96,96,96,PixelFormats.Pbgra32);output.Render(v);output.Freeze();return output;
    }
    internal static string Folder {
        get {
#if MANAGED
            return Directory.CreateDirectory(Path.Combine(Bridge.Root,"Test Desktop")).FullName;
#else
            string path=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolderOption.Create);
            if(string.IsNullOrWhiteSpace(path)||!Directory.Exists(path))throw new IOException("无法定位 Windows 桌面，请检查桌面目录。");
            return path;
#endif
        }
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
    static extern void SHChangeNotify(int eventId,uint flags,string path,IntPtr unused);
    const int Created=2,Deleted=4,Updated=0x2000;
    static void Notify(int change,string path){
        // SHCNF_PATHW | SHCNF_FLUSHNOWAIT. Notify Explorer about the final name, never the temporary link.
        SHChangeNotify(change,0x2005,path,IntPtr.Zero);
    }
    internal static string Shortcut(string folder,AppEntry app,string disk){
        if(!AppEntry.Valid(app.Package)||!AppEntry.Disk(disk)||!app.Launchable)throw new InvalidDataException("没有可用的启动入口。");
        string safe=new string(app.Label.Where(c=>char.IsLetterOrDigit(c)||c==' '||c=='-'||c=='_').Take(48).ToArray()).Trim();
        if(safe=="")safe="Android";
        var stem=Path.Combine(folder,safe+" (VioDroid)");
        var dir=Path.Combine(Bridge.Root,"icons",disk);
        Directory.CreateDirectory(dir);
        var icon=Path.Combine(dir,Guid.NewGuid().ToString("N")+".ico");
        var tmp=Path.Combine(folder,"VioDroid-"+Guid.NewGuid().ToString("N")+".lnk");
        string command="--open "+app.Package+" "+disk;
        bool done=false;
        try{
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            for(int n=1;n<=100;n++){
                string target=stem+(n==1?"":" "+n)+".lnk";
                if(File.Exists(target)){
                    dynamic old=shell.CreateShortcut(target);
                    if(string.Equals((string)old.TargetPath,Exe,StringComparison.OrdinalIgnoreCase)&&(string)old.Arguments==command){
                        Notify(Updated,target);
                        return target;
                    }
                    continue;
                }
                using(var mem=new MemoryStream()){
                    var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(Icon(app,true)));enc.Save(mem);
                    using(var f=new BinaryWriter(new FileStream(icon,FileMode.CreateNew,FileAccess.Write))){
                        f.Write(new byte[]{0,0,1,0,1,0,96,96,0,0,1,0,32,0});f.Write((int)mem.Length);f.Write(22);f.Write(mem.ToArray());
                    }
                }
                dynamic link=shell.CreateShortcut(tmp);
                link.TargetPath=Exe;link.WorkingDirectory=Bridge.Bin;link.Arguments=command;
                link.IconLocation=icon+",0";link.Description="VioDroid · "+app.Package;link.Save();
                if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new IOException("Windows 未能保存桌面快捷方式。");
                File.Move(tmp,target);done=true;
                Notify(Created,target);
                try{Bridge.Save(Path.Combine(dir,app.Package+".json"),new{link=Path.GetFileName(target),icon=Path.GetFileName(icon)});}
                catch(IOException){}catch(UnauthorizedAccessException){}
                return target;
            }
            throw new IOException("同名快捷方式过多。");
        }finally{if(File.Exists(tmp))File.Delete(tmp);if(!done&&File.Exists(icon))File.Delete(icon);}
    }
    internal static void RemoveOwned(string folder,string package,string disk){
        if(!AppEntry.Disk(disk)||!AppEntry.Valid(package))return;
        string dir=Path.Combine(Bridge.Root,"icons",disk),record=Path.Combine(dir,package+".json");
        if(!File.Exists(record)||new FileInfo(record).Length>4096)return;
        var data=Bridge.Json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(record));
        string leaf=data.S("link"),ico=data.S("icon");
        if(leaf!=Path.GetFileName(leaf)||!leaf.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||
            !System.Text.RegularExpressions.Regex.IsMatch(ico,@"\A[a-f0-9]{32}\.ico\z"))return;
        string path=Path.Combine(folder,leaf),icon=Path.Combine(dir,ico);
        if(!File.Exists(path))return;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic old=shell.CreateShortcut(path);
        if(!string.Equals((string)old.TargetPath,Exe,StringComparison.OrdinalIgnoreCase)||old.Arguments!="--open "+package+" "+disk||
            !string.Equals(((string)old.IconLocation).Replace(", ",","),icon+",0",StringComparison.OrdinalIgnoreCase))return;
        File.Delete(path);Notify(Deleted,path);File.Delete(icon);File.Delete(record);
    }
    const string Key=@"Software\Classes\", Prog="VioDroid.Apk.1";
    static string Command {get{return "\""+Exe+"\" --install \"%1\"";}}
    internal static bool Registered {
        get{using(var k=Registry.CurrentUser.OpenSubKey(Key+Prog+@"\shell\open\command"))return k!=null&&(string)k.GetValue("")==Command;}
    }
    internal static void Register(bool enable){
        using(var classes=Registry.CurrentUser.CreateSubKey(Key.TrimEnd('\\'))){
            if(enable){
                using(var verb=classes.CreateSubKey(Prog+@"\shell\open\command"))verb.SetValue("",Command);
                using(var key=classes.CreateSubKey(Prog))key.SetValue("","通过 VioDroid 安装 Android 应用");
                using(var menu=classes.CreateSubKey(@".apk\OpenWithProgids"))menu.SetValue(Prog,new byte[0],RegistryValueKind.None);
            }else if(Registered){
                using(var menu=classes.OpenSubKey(@".apk\OpenWithProgids",true))if(menu!=null)menu.DeleteValue(Prog,false);
                classes.DeleteSubKeyTree(Prog,false);
            }
        }
    }
}

static class Program {
    static readonly SecurityIdentifier Sid=WindowsIdentity.GetCurrent().User;
    static readonly string Channel="VioDroid-"+Sid.Value+"-"+System.Diagnostics.Process.GetCurrentProcess().SessionId;
    internal static bool Valid(string[] a){
        return a!=null&&(a.Length==0||(a.Length==1&&(a[0]=="--start"||a[0]=="--stop"||a[0]=="--install-picker"))||(a.Length==3&&a[0]=="--open"&&AppEntry.Valid(a[1])&&AppEntry.Disk(a[2]))||
            (a.Length==2&&a[0]=="--install"&&!string.IsNullOrEmpty(a[1])&&a[1].EndsWith(".apk",StringComparison.OrdinalIgnoreCase)));
    }
    internal static void Listen(string channel,Func<bool> keepListening,Action<string[]> receive){
        var acl=new PipeSecurity();acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(Sid,PipeAccessRights.FullControl,AccessControlType.Allow));
        while(keepListening()){
            try{
                using(var pipe=new NamedPipeServerStream(channel,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,acl)){
                    pipe.WaitForConnection();
                    var buffer=new byte[32768];int pos=0;
                    while(pos<buffer.Length){
                        var read=pipe.ReadAsync(buffer,pos,buffer.Length-pos);
                        if(!read.Wait(2500)){pos=0;break;}
                        if(read.Result==0)break;
                        pos+=read.Result;
                    }
                    if(pos==0||pos==buffer.Length)continue;
                    var cmd=Bridge.Json.Deserialize<string[]>(Encoding.UTF8.GetString(buffer,0,pos));
                    if(Valid(cmd))receive(cmd);
                }
            }catch(Exception error){
#if CHECKS
                Console.Error.WriteLine(error);
#else
                System.Diagnostics.Debug.WriteLine(error.Message);
#endif
                Thread.Sleep(100);
            }
        }
    }
    internal static void Forward(string channel,string[] args){
        using(var client=new NamedPipeClientStream(".",channel,PipeDirection.Out,PipeOptions.None,TokenImpersonationLevel.Identification)){
            client.Connect(6000);
            var data=Encoding.UTF8.GetBytes(Bridge.Json.Serialize(args));
            if(data.Length>=32768)throw new IOException("文件路径过长。");
            client.Write(data,0,data.Length);client.Flush();
            // An immediate close can race the server's WaitForConnection when
            // several shortcuts are opened in succession. EOF still ends the message.
            var drained=System.Threading.Tasks.Task.Run(()=>client.WaitForPipeDrain());
            if(!drained.Wait(3000))throw new TimeoutException("管理器未及时读取应用请求。");
        }
    }
    internal static bool Login(string[] args){return args!=null&&args.Length==1&&args[0]==VioStartup.Flag;}
    [STAThread] public static void Main(string[] args){
        if((args.Length==1&&args[0]=="--setup-status")||(args.Length==3&&args[0]=="--prepare-local")){
            Environment.ExitCode=1;
            try{
                bool firstSetup;
                using(var gate=new Mutex(true,@"Local\"+Channel,out firstSetup)){
                    if(!firstSetup){Environment.ExitCode=4;return;}
                    Bridge.CheckEngine();
                    Directory.CreateDirectory(Bridge.Root);
                    using(var lease=new FileStream(Path.Combine(Bridge.Root,"manager.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                        var session=new Session(Bridge.Call);
                        Environment.ExitCode=args.Length==1?session.Provision():session.Provision(args[1],args[2]);
                    }
                }
            }catch(Exception ex){Console.Error.WriteLine(ex.Message);}
            return;
        }
        if(args.Length==3&&args[0]=="--shortcut"){
            Environment.ExitCode=1;
            if(!AppEntry.Valid(args[1])||!AppEntry.Disk(args[2]))return;
            try{
                Bridge.CheckEngine();
                var result=new Session(Bridge.Call).OfflineShortcut(args[1],args[2]);
                Environment.ExitCode=result=="accepted"?0:result=="stale-disk"||result=="not-found"?2:1;
            }catch(Exception){Environment.ExitCode=1;}
            return;
        }
        bool login=Login(args);
        try{
            if(args.Length==1&&args[0].EndsWith(".apk",StringComparison.OrdinalIgnoreCase))args=new[]{"--install",args[0]};
            if(!login&&!Valid(args))throw new ArgumentException("请直接打开 VioDroid 或选择 .apk 文件。");
            if(args.Length==2)args[1]=Path.GetFullPath(args[1]);
            bool first;
            using(var mutex=new Mutex(true,@"Local\"+Channel,out first)){
                if(!first){
                    if(!login)Forward(Channel,args);
                    return;
                }
                Bridge.CheckEngine();
                Directory.CreateDirectory(Bridge.Root);
                using(var ownership=new FileStream(Path.Combine(Bridge.Root,"manager.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                    var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    var host=new Dashboard(new Session(Bridge.Call));
                    app.MainWindow=host;
                    app.Startup+=(s,e)=>{
                        host.Start(args);
                        new Thread(()=>VioContract.Serve(VioContract.Address,()=>!host.Dispatcher.HasShutdownStarted,
                            req=>host.Dispatcher.Invoke(new Func<VioContract.Reply>(()=>host.Handle(req))))){IsBackground=true,Name="VioDroid IPC v1"}.Start();
                        new Thread(()=>Listen(Channel,()=>!host.Dispatcher.HasShutdownStarted,cmd=>host.Dispatcher.BeginInvoke(new Action(()=>host.Request(cmd))))){IsBackground=true,Name="VioDroid activation"}.Start();
                    };
                    app.Run();
                }
                mutex.ReleaseMutex();
            }
        }catch(Exception ex){if(!login)MessageBox.Show(ex.Message,"VioDroid",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
