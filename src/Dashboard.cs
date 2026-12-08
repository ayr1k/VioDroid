using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

sealed partial class Dashboard:PanelWindow {
    readonly Session session;
    readonly CheckBox loginSwitch=VioStartup.Toggle("开机自启动");
    Forms.ToolStripMenuItem loginMenu;
    internal static string LoginPath {
        get{
#if MANAGED
            return Path.Combine(Bridge.Root,"VioDroid.exe");
#else
            return Desktop.Exe;
#endif
        }
    }
    internal bool? RefreshLogin(){
        var setting=VioStartup.State(LoginPath);
        loginSwitch.IsEnabled=setting.HasValue;
        loginSwitch.IsChecked=setting==true;
        if(loginMenu!=null){loginMenu.Checked=setting==true;loginMenu.Enabled=setting.HasValue;}
        return setting;
    }
    void SetLogin(bool value){
        try{VioStartup.Set(LoginPath,value);}
        catch(Exception e){Fail(e);}
        finally{RefreshLogin();}
    }
    internal static bool WarmAtLogin(Session s){return s.Disk!=""&&s.IsOS&&s.Birth=="";}

    readonly Queue<Func<Task>> jobs=new Queue<Func<Task>>();
    readonly TextBlock note=Text("",13,Muted),status=Text("",14,Purple,true);
    readonly StackPanel shelf=Stack();
    readonly Border stateDot=Box(null,Purple,0,6);
    readonly Grid content=new Grid();
    readonly Button start,install,configure,refresh;
    readonly ProgressBar bar=new ProgressBar{Height=3,Foreground=Paint(Purple),Background=Paint(Soft),Visibility=Visibility.Hidden};
    readonly DispatcherTimer health=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
    readonly object channel=new object();
    readonly TextBox filter=new TextBox{Width=188,FontSize=14,Padding=new Thickness(10,8,10,8),BorderBrush=Paint("#E3DFF0"),ToolTip="按应用名称或包名搜索"};
    Forms.NotifyIcon tray;Forms.ToolStripMenuItem association;
    readonly Dictionary<string,AppWindow> windows=new Dictionary<string,AppWindow>();
    internal readonly DisplayBus Bus;
    readonly DispatcherTimer tasks=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    readonly System.Diagnostics.Stopwatch idle=System.Diagnostics.Stopwatch.StartNew();
    bool trimmed,checking;
    HashSet<string> alerts;
    internal int WindowCount {get{return windows.Count+(primary==null?0:1);}}
    internal void ReleaseDisplay(DisplayBus.Slot slot){Enqueue(()=>Work(()=>Bus.Close(slot)));}
    bool sharedThisRun;
    internal bool CanSendText(Window owner){
        if(session.Options.Clipboard||sharedThisRun)return true;
        sharedThisRun=MessageBox.Show(owner,
            "本次运行允许输入法和粘贴使用 Android 共享剪贴板吗？提交的文字可能被其他 Android 应用读取。只会在你粘贴时读取 Windows 剪贴板。\n\n可在环境设置中长期启用「文本互通」。",
            "VioDroid · 文本输入",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        return sharedThisRun;
    }
    internal Task PastePrimary(string text,Func<bool> active){
        return Work(()=>{
            if(!active())return;
            session.WriteClipboard(text);
            if(active())session.PastePrimary();
        });
    }
    async void Observe(){
        if(checking||busy||windows.Count==0||!session.Ready||session.Paused)return;
        checking=true;
        try{
            var views=windows.Values.Where(v=>v.Attached&&!v.Recovering&&!v.NeedsVideoReset).ToArray();
            var expected=views.ToDictionary(v=>v.Display,v=>v.Package);
            var diagnose=views.Where(v=>v.NeedsDiagnosis).Select(v=>v.Display).ToArray();
            var birth=session.Birth;
            Dictionary<int,ScreenState> map=null;
            var notes=new Dictionary<int,string>();
            await Work(()=>{
                try{
                    map=session.WatchDisplays(expected,notes);
                    foreach(int id in diagnose)map[id]=session.Diagnose(expected[id],map[id]);
                }catch(IOException){map=expected.ToDictionary(p=>p.Key,p=>ScreenState.Unavailable);}
            });
            if(busy||birth!=session.Birth)return;
            foreach(var view in views){
                ScreenState state;
                string evidence;notes.TryGetValue(view.Display,out evidence);
                if(!view.Recovering&&map.TryGetValue(view.Display,out state))view.Observe(state,evidence);
            }
        }catch(Exception e){note.Text="窗口检查暂不可用 · "+e.Message;}
        finally{checking=false;}
    }
    bool busy,quitting,loaded;
    internal Dashboard(Session runtime,DisplayBus bus=null){
        Bus=bus??new DisplayBus();
        session=runtime;Width=840;Height=Math.Min(636,SystemParameters.WorkArea.Height-24);MinWidth=760;MinHeight=490;Title="VioDroid";
        var brand=Row(Pic(Desktop.Logo,38),Gap(Text("VioDroid",25,Ink,true),0,10),Gap(Box(Text("1.1.8",12,"#0967C8",true),"#E6F2FF",6,7),0,12));
        configure=Button("环境设置",()=>Enqueue(()=>Settings(false)));
        install=Button("＋  安装 APK",Browse,true);
        start=Button("",()=>Enqueue(Toggle),true);
        refresh=Button("刷新",()=>Enqueue(Sync));
        var page=new DockPanel();
        var heading=Gap(Pair(brand,Row(configure,Gap(install,0,10))),0,0,0,22);
        DockPanel.SetDock(heading,Dock.Top);page.Children.Add(heading);
        stateDot.Height=10;stateDot.Width=10;stateDot.VerticalAlignment=VerticalAlignment.Center;
        var banner=Box(Pair(Stack(Row(stateDot,Gap(status,0,9)),Gap(note,7)),Gap(start,0,14)),White,20);
        DockPanel.SetDock(banner,Dock.Top);page.Children.Add(banner);
        DockPanel.SetDock(bar,Dock.Top);page.Children.Add(bar);
        filter.TextChanged+=(s,e)=>{if(!busy)RenderApps();};
        var search=Row(Text("搜索",13,Muted),Gap(filter,0,8),Gap(refresh,0,10));
        var title=Gap(Pair(Text("我的应用",21,Ink,true),search),23,0,0,15);DockPanel.SetDock(title,Dock.Top);page.Children.Add(title);
        var footer=Gap(Pair(Row(Button("系统与恢复",()=>Enqueue(SystemPanel)),Gap(loginSwitch,0,20)),
            Text("VioDroid OS 1.0 R5   /   Android 13",12,Muted)),15);
        DockPanel.SetDock(footer,Dock.Bottom);page.Children.Add(footer);
        page.Children.Add(new ScrollViewer{Content=shelf,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        content.Children.Add(Gap(page,24,28,28,19));Content=Box(content,Bg,0,0);
        loginSwitch.Click+=(s,e)=>SetLogin(loginSwitch.IsChecked==true);
        Activated+=(s,e)=>RefreshLogin();
        RefreshLogin();
        AllowDrop=true;
        Drop+=(s,e)=>{
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files!=null&&files.Length==1&&Program.Valid(new[]{"--install",files[0]}))Request(new[]{"--install",files[0]});
            else note.Text="请一次拖入一个 .apk 文件。";
        };
        Closing+=(s,e)=>{if(!quitting){e.Cancel=true;Hide();}};
        Closed+=(s,e)=>{health.Stop();tasks.Stop();Bus.Dispose();if(tray!=null){tray.Visible=false;tray.Dispose();}};
        health.Tick+=(s,e)=>{
            RefreshLogin();
            if(!busy&&session.Birth!="")CheckHealth();
        };
        Render();
    }
    bool sampling;
    async void CheckHealth(){
        if(sampling)return;
        sampling=true;
        try{
            string previous=session.Birth;
            bool paused=session.Paused;
            HashSet<string> found=null;
            bool empty=WindowCount==0;
            double seconds=idle.Elapsed.TotalSeconds;
            await Work(()=>{
                session.Refresh();
                if(session.Birth==""||session.Paused||!session.Ready)return;
                if(session.Options.Notify)found=session.Notifications();
                if(!empty)return;
                if(seconds>=60&&!trimmed){session.Trim();trimmed=true;}
                if(session.Options.Idle>0&&seconds>=session.Options.Idle*60&&!session.Options.Notify&&!session.MediaPlaying())
                    session.Pause(true);
            });
            if(found!=null){
                if(alerts!=null&&tray!=null){
                    var first=found.Except(alerts).FirstOrDefault();
                    if(first!=null){
                        var app=session.Apps.FirstOrDefault(a=>a.Package==first.Split('|')[0]);
                        if(app!=null)tray.ShowBalloonTip(4500,app.Label,"有新的 Android 通知，请打开应用查看。",Forms.ToolTipIcon.Info);
                    }
                }
                alerts=found;
            }
            if(previous!=session.Birth&&!busy&&!quitting){
                ClosePrimary();foreach(var view in windows.Values.ToArray())view.Close();
                alerts=null;trimmed=false;
            }
            if((previous!=session.Birth||paused!=session.Paused)&&!busy&&!quitting)Render();
        }catch(Exception e){if(!busy)note.Text=e.Message;}
        finally{sampling=false;}
    }
    void Reveal(){
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();
    }
    internal void Start(string[] args){
        using(var input=typeof(Dashboard).Assembly.GetManifestResourceStream("TrayIcon"))
        using(var ico=new System.Drawing.Icon(input,Forms.SystemInformation.SmallIconSize))
            tray=new Forms.NotifyIcon{Text="VioDroid 1.1.8",Icon=(System.Drawing.Icon)ico.Clone()};
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开 VioDroid",null,(s,e)=>Reveal());
        menu.Items.Add("安装 APK…",null,(s,e)=>Browse());
        association=new Forms.ToolStripMenuItem("添加到 APK 打开方式"){Checked=Desktop.Registered};
        association.Click+=(s,e)=>{
            try{Desktop.Register(!Desktop.Registered);association.Checked=Desktop.Registered;}
            catch(Exception ex){Fail(ex);}
        };
        menu.Items.Add(association);
        loginMenu=new Forms.ToolStripMenuItem("开机自启动");
        loginMenu.Click+=(s,e)=>SetLogin(!loginMenu.Checked);
        menu.Items.Add(loginMenu);menu.Opening+=(s,e)=>RefreshLogin();
        menu.Items.Add("停用 Windows 集成并退出…",null,(s,e)=>Enqueue(DisableIntegration));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("停止环境并退出",null,(s,e)=>Enqueue(Exit));
        tray.ContextMenuStrip=menu;tray.DoubleClick+=(s,e)=>Reveal();tray.Visible=true;
        health.Start();tasks.Tick+=(s,e)=>Observe();tasks.Start();
        if(Program.Login(args)){
            Enqueue(async ()=>{
                try{
                    await Work(session.Load);loaded=true;
                    if(WarmAtLogin(session))await Sync();
                }catch(Exception){
                    tray.ShowBalloonTip(4500,"VioDroid","后台启动未完成，请打开管理器检查环境。",Forms.ToolTipIcon.Warning);
                }
            });
            return;
        }
        if(args.Length!=3)Reveal();
        Enqueue(async ()=>{await Work(session.Load);loaded=true;});
        Request(args);
    }
    internal void Request(string[] args){
        if(quitting||!Program.Valid(args))return;
        if(args.Length==0){Reveal();return;}
        if(args.Length==1&&args[0]=="--install-picker"){Browse();return;}
        if(args.Length==1){
            Reveal();
            Enqueue(async ()=>{
                if(!loaded)throw new IOException("请先检查运行环境。");
                if(args[0]=="--start"){
                    if(session.Disk==""||(!session.IsOS&&session.Birth==""))await Settings(true);
                    else await Sync();
                }else if(session.Birth!="")await Toggle();
            });
            return;
        }
        if(args.Length==2){
            Reveal();
            Enqueue(async ()=>{
                if(session.Disk==""||(!session.IsOS&&session.Birth=="")){
                    await Settings(true,args[1]);return;
                }
                await Install(args[1]);
            });
        }else Enqueue(()=>Launch(args[1],args[2]));
    }
    void Browse(){Reveal();string apk=Choose("Android 应用包|*.apk","");if(apk!=null)Request(new[]{"--install",apk});}
    internal Task Work(Action action){return Task.Run(()=>{lock(channel)action();});}
    internal bool Busy {get{return busy;}}
    static string HomeFolder {get{return Desktop.Folder;}}
    void Fail(Exception e){Reveal();note.Text="操作未完成，请检查提示。";MessageBox.Show(this,e.Message,"VioDroid",MessageBoxButton.OK,MessageBoxImage.Warning);}
    async void Enqueue(Func<Task> job){
        if(quitting)return;
        if(jobs.Count>=12){Reveal();note.Text="等待处理的请求较多，请稍后重试。";return;}
        jobs.Enqueue(job);if(busy)return;
        busy=true;content.IsEnabled=false;bar.Visibility=Visibility.Visible;bar.IsIndeterminate=true;
        try{
            while(jobs.Count!=0&&!quitting){
                Exception error=null;
                try{await jobs.Dequeue()();}catch(Exception ex){error=ex;}
                if(error!=null){
                    try{await Work(session.Refresh);}catch(Exception){}
                    if(!quitting)Render();
                    Fail(error);
                }
                if(!quitting)Render();
            }
        }finally{busy=false;content.IsEnabled=true;bar.IsIndeterminate=false;bar.Visibility=Visibility.Hidden;}
    }
    internal void Render(){
        bool empty=session.Disk=="",running=session.Birth!="";
        status.Text=empty?"尚未启用运行环境":!session.IsOS?"需要升级 VioDroid OS":session.Paused?"已休眠 · 打开应用时唤醒":!running?"运行环境已停止":session.Ready?"运行环境已就绪":session.StartFailed?"启动检查未通过 · 请停止后重试":"Android 正在启动";
        stateDot.Background=Paint(empty?"#ACA6BB":running?"#26B879":"#E7A437");
        start.Content=empty?"启用 VioDroid":!session.IsOS&&!running?"升级运行环境":running?"停止环境":"启动环境";
        configure.IsEnabled=!running;configure.ToolTip=running?"停止后可调整运行环境":null;
        refresh.IsEnabled=!empty&&session.IsOS;
        note.Text=empty?"选择 Android 13 镜像和 QEMU，即可开始安装应用。":
            "2 核  ·  3 GiB 内存  ·  "+(session.Online?"NAT 网络":"离线")+"  ·  "+session.Apps.Count+" 个应用  ·  "+WindowCount+" / 3 个窗口"+(session.Gpu?"  ·  VirGL":"");
        RenderApps();
    }
    void RenderApps(){
        shelf.Children.Clear();
        string query=filter.Text.Trim();
        var apps=session.Apps.Where(a=>a.Label.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||a.Package.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToList();
        if(apps.Count==0){
            var symbol=Box(Text("↓",30,Purple,true),Soft,0,18);symbol.Width=60;symbol.Height=60;
            ((TextBlock)symbol.Child).TextAlignment=TextAlignment.Center;symbol.HorizontalAlignment=HorizontalAlignment.Center;
            var caption=Text(query!=""?"没有匹配的应用":"把 APK 拖到这里",18,Ink,true);caption.HorizontalAlignment=HorizontalAlignment.Center;
            var hint=Text(query!=""?"试试应用名称或完整包名。":"也可以点击右上角的「安装 APK」选择文件。",14,Muted);hint.HorizontalAlignment=HorizontalAlignment.Center;
            shelf.Children.Add(Box(Stack(symbol,Gap(caption,14),Gap(hint,7)),White,39));return;
        }
        foreach(var app in apps){
            var item=app;
            var name=Text(app.Label,16,Ink,true);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
            var detail=Text(app.Package,12,Muted);detail.TextWrapping=TextWrapping.NoWrap;detail.TextTrimming=TextTrimming.CharacterEllipsis;
            var title=Stack(name,Gap(detail,5));title.VerticalAlignment=VerticalAlignment.Center;
            var left=new DockPanel();var icon=Gap(Pic(Desktop.Icon(app,false),46),0,0,14);DockPanel.SetDock(icon,Dock.Left);left.Children.Add(icon);left.Children.Add(title);
            var open=Button(app.Launchable?(windows.ContainsKey(app.Package)?"切换":session.UsesPrimary(item.Package)?"兼容启动":"打开"):"无入口",()=>Enqueue(()=>Launch(item.Package,session.Disk)),true);
            var shortcut=Button("添加到桌面",()=>{try{
                var path=Desktop.Shortcut(HomeFolder,item,session.Disk);
                note.Text="桌面快捷方式已就绪 · "+Path.GetFileNameWithoutExtension(path);
            }catch(Exception e){Fail(e);}});
            shortcut.ToolTip="创建桌面快捷方式，已有图标会自动刷新";
            shortcut.IsEnabled=open.IsEnabled=app.Launchable;
            var row=Box(Pair(left,Gap(Row(shortcut,Gap(Button("管理",()=>Enqueue(()=>Manage(item))),0,8),Gap(open,0,8)),0,10)),White,15);
            row.ToolTip=app.Package;
            left.MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2&&item.Launchable)Enqueue(()=>Launch(item.Package,session.Disk));};
            shelf.Children.Add(Gap(row,0,0,0,9));
        }
    }
    async Task Settings(bool run,string pending=null){
        if(session.Birth!="")throw new IOException("请先停止运行环境。");
        var dialog=new Setup(session,run){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        string path=dialog.Iso,exe=dialog.Qemu;bool nat=dialog.Net;
        var features=dialog.Features;
        note.Text="正在校验镜像并生成 VioDroid OS 1.0 R5…";
        await Work(()=>session.Configure(path,exe,nat,features));
        if(run){
            if(pending!=null)await Install(pending);else await Sync();
        }
    }
    async Task Sync(){
        idle.Restart();trimmed=false;
        note.Text="正在连接 Android 并读取应用，首次启动可能需要几分钟…";
        await Work(()=>{session.Ensure(session.Disk);session.Catalog();});
    }
    async Task Toggle(){
        if(session.Disk==""||(!session.IsOS&&session.Birth=="")){await Settings(true);return;}
        if(session.Birth==""){await Sync();return;}
        if(MessageBox.Show(this,"所有 Android 应用将停止。请先保存工作。","停止运行环境？",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
        await ShutdownRuntime();
    }
    async Task ShutdownRuntime(){
        ClosePrimary();foreach(var window in windows.Values.ToArray())window.Close();
        await Work(Bus.Dispose);alerts=null;
        note.Text="正在等待 Android 安全关机…";await Work(session.Stop);
    }
    async Task DisableIntegration(){
        Reveal();
        if(MessageBox.Show(this,"停止 Android，关闭当前程序的开机自启动，撤销 APK 打开方式，并移除本版记录且仍指向本程序的桌面快捷方式？系统镜像和应用数据会保留。","停用 Windows 集成",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(!loaded)throw new IOException("请先检查运行环境。");
        await ShutdownRuntime();
        VioStartup.Set(LoginPath,false);
        if(Desktop.Registered)Desktop.Register(false);
        foreach(var app in session.Apps)Desktop.RemoveOwned(HomeFolder,app.Package,session.Disk);
        quitting=true;Close();Application.Current.Shutdown();
    }
    async Task Exit(){
        if(session.Birth!=""&&MessageBox.Show("将停止 Android 和所有运行中的应用，请先保存工作。","退出 VioDroid？",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
        if(loaded||session.Birth!="")await ShutdownRuntime();
        quitting=true;Close();Application.Current.Shutdown();
    }
    async Task Install(string path){
        Reveal();note.Text="正在检查 APK…";Apk apk=null;
        try{
            await Work(()=>apk=Apk.Stage(path,session.Disk));
            var ask=new ConfirmApk(apk,session.Apps.Any(a=>a.Package==apk.Package),session.Device){Owner=this};
            if(ask.ShowDialog()!=true)return;
            note.Text="正在启动 Android 并安装应用…";AppEntry installed=null;
            await Work(()=>installed=session.Install(apk));
            if(installed==null||!installed.Launchable){MessageBox.Show(this,"Android 已接受安装，但没有可启动的应用入口。","VioDroid");return;}
            if(ask.Link){
                try{Desktop.Shortcut(HomeFolder,installed,session.Disk);}
                catch(Exception ex){MessageBox.Show(this,"应用已安装。未能创建桌面快捷方式。\n"+ex.Message,"VioDroid");}
            }
            if(MessageBox.Show(this,"已安装 "+installed.Label+"。现在打开吗？","VioDroid",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
                await Launch(installed.Package,session.Disk);
        }finally{if(apk!=null)apk.Dispose();}
    }
    internal bool PrimaryOpen {get{return primary!=null;}}
    internal void RestoreTask(AppWindow view,DisplayBus.Slot port){
        var birth=session.Birth;
        Enqueue(async ()=>{
            if(!view.Attached||port.Released||session.Birth!=birth||PrimaryOpen)return;
            bool moved=false;
            try{await Work(()=>moved=session.RecoverPlacement(port.Package,port.Display));}
            catch(IOException){}
            if(view.Attached&&!port.Released)view.Observe(moved?ScreenState.Owned:ScreenState.Primary);
        });
    }
    internal void RecoverWindow(AppWindow view,DisplayBus.Slot port,bool primaryMode,bool remember){
        var disk=session.Disk;
        var birth=session.Birth;
        Enqueue(async ()=>{
            AppWindow current;
            if(!windows.TryGetValue(view.Package,out current)||current!=view||session.Disk!=disk||
                session.Birth!=birth||!view.CanRecover)return;
            if(primaryMode){
                // The user's explicit choice is required before displaying the shared screen.
                view.Close();
                await Work(()=>Bus.Close(port));
                await LaunchPrimary(view.Package,disk,remember);
                return;
            }
            if(!view.Attached){
                view.Close();
                await Launch(view.Package,disk);
                return;
            }
            bool resetVideo=view.NeedsVideoReset;
            view.BeginRetry();
            try{
                await Work(()=>{
                    if(resetVideo)Bus.Configure(port,port.Preset);
                    session.StartOn(view.Package,port.Display);
                });
                view.EndRetry(null);
            }catch(DisplayLaunchException ex){view.EndRetry(ex.Message);}
            catch(Exception){view.EndRetry("无法重新连接 Android，请检查运行环境。");}
        });
    }
    internal async Task Launch(string package,string disk){
        if(!AppEntry.Disk(disk)||disk!=session.Disk)throw new IOException("快捷方式已过期。请从应用列表重新创建。");
        AppWindow existing;
        if(windows.TryGetValue(package,out existing)){existing.BringBack();return;}
        if(session.UsesPrimary(package)){await LaunchPrimary(package,disk,false);return;}
        if(WindowCount>=3)throw new IOException("本版支持同时打开 3 个应用。请先关闭一个窗口。");
        idle.Restart();trimmed=false;
        note.Text="正在打开 "+package+"…";
        var app=session.Apps.FirstOrDefault(a=>a.Package==package)??new AppEntry{Label=package,Package=package};
        var view=new AppWindow(this,session,app);windows.Add(package,view);
        view.Closed+=(s,e)=>{
            windows.Remove(package);idle.Restart();trimmed=false;
            if(!busy&&!quitting)Render();
        };
        view.Show();
        DisplayBus.Slot port=null;
        DisplayLaunchException problem=null;
        try{
            string preset=view.CurrentPreset;
            await Work(()=>{
                session.Prepare(package,disk);
                port=Bus.Open(session.Monitor,package,preset);
                session.StartOn(package,port.Display);
            });
            view.Connect(port);
            if(view.Attached)session.Record(package,"display-confirmed");
        }catch(DisplayLaunchException error){problem=error;
        }catch{
            session.Record(package,port==null?"environment-error":"display-error");
            if(port!=null)ReleaseDisplay(port);
            if(windows.ContainsKey(package))view.Close();throw;
        }
        if(problem!=null){
            session.Record(package,"display-error",problem.Message);
            if(port!=null)await Work(()=>Bus.Close(port));
            if(!windows.ContainsKey(package))return;
            view.Close();
            if(session.Gpu)throw new IOException(problem.Message+" 如需使用主屏兼容窗口，请先停机并关闭 VirGL。");
            var choice=new LaunchChoice(app.Label,problem.Message);
            if(IsVisible)choice.Owner=this;
            if(choice.ShowDialog()==true)await LaunchPrimary(package,disk,choice.Remember);
        }
    }
}
