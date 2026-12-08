using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;

// This is explicitly the whole VM screen, never presented as an isolated app.
// Only one RFB reader owns it. The independent VD10 display channel stays separate.
sealed class CompatibilityWindow:PanelWindow {
    readonly Image surface=new Image{Stretch=Stretch.Uniform};
    readonly TextBlock status=Text("正在连接 Android 主屏…",12,Muted);
    readonly DispatcherTimer poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1200)};
    readonly Dashboard host;
    readonly Button auto;
    PrimaryDisplay info=new PrimaryDisplay(-1,false);
    bool sampling,manual;
    int focusVersion;
    readonly System.Threading.SemaphoreSlim pasteGate=new System.Threading.SemaphoreSlim(1);
    int turns=-1;
    Viewer viewer;
    internal bool Failed {get;private set;}
    internal CompatibilityWindow(Dashboard owner){
        host=owner;
        Title="VioDroid  ·  Android 主屏兼容窗口";
        Width=Math.Min(1000,SystemParameters.WorkArea.Width-32);
        Height=Math.Min(690,SystemParameters.WorkArea.Height-48);
        MinWidth=360;MinHeight=270;
        var layout=new DockPanel();
        auto=Button("自动",()=>{manual=false;Apply(info.Turns<0?0:info.Turns);RefreshOrientation();});
        var rotate=Button("旋转 90°",()=>{manual=true;Apply((turns+1)%4);});
        rotate.ToolTip="按顺时针方向旋转画面，同步调整点击位置";
        auto.ToolTip="跟随 Android 主屏方向";
        var label=Text("Android 主屏",13,Ink,true);
        label.ToolTip="此窗口可见其他应用和通知";
        var banner=Box(Pair(Stack(label,Gap(status,3)),Row(auto,Gap(rotate,0,6))),White,9,0);
        poll.Tick+=(s,e)=>RefreshOrientation();
        DockPanel.SetDock(banner,Dock.Top);layout.Children.Add(banner);
        layout.Children.Add(Box(surface,"#111321",0,0));Content=layout;
        Closed+=(s,e)=>{poll.Stop();if(viewer!=null)viewer.Dispose();viewer=null;surface.Source=null;};
        Deactivated+=(s,e)=>{System.Threading.Interlocked.Increment(ref focusVersion);if(viewer!=null)viewer.ReleaseInput();};
        Closed+=(s,e)=>System.Threading.Interlocked.Increment(ref focusVersion);
        InputMethod.SetIsInputMethodEnabled(surface,true);
        PreviewKeyDown+=(s,e)=>{
            if(!surface.IsKeyboardFocused||viewer==null||Failed||!AppWindow.PasteGesture(e.Key,Keyboard.Modifiers))return;
            e.Handled=true;
            if(!e.IsRepeat)Commit(null);
        };
        PreviewTextInput+=(s,e)=>{
            if(!surface.IsKeyboardFocused||viewer==null||Failed||string.IsNullOrEmpty(e.Text)||char.IsControl(e.Text[0]))return;
            e.Handled=true;Commit(e.Text);
        };
    }
    async void Commit(string value){
        try{
            if(!host.CanSendText(this)||!IsActive||viewer==null)return;
            int epoch=focusVersion;
            string text=value??Clipboard.GetText();
            if(string.IsNullOrEmpty(text))throw new IOException("Windows 剪贴板中没有文本。");
            await pasteGate.WaitAsync();
            try{
                if(epoch==focusVersion&&IsActive&&!Failed)
                    await host.PastePrimary(text.Replace("\r\n","\n"),()=>System.Threading.Volatile.Read(ref focusVersion)==epoch);
            }finally{pasteGate.Release();}
        }catch(Exception e){status.Text=e.Message;}
    }
    void Apply(int next){
        if(viewer==null||next<0)return;
        bool reshape=turns<0||((turns^next)&1)!=0;
        turns=next;
        bool swap=info.Turns>=0&&((info.Turns^next)&1)!=0;
        viewer.AlignPrimary(turns,info.Touch,swap?info.Height:info.Width,swap?info.Width:info.Height);
        auto.IsEnabled=manual;
        status.Text=(manual?"手动":info.Turns<0?"方向未知":"自动")+" · "+(info.Touch?"触控":"鼠标")+" · 可见其他应用和通知";
        if(reshape&&WindowState==WindowState.Normal){
            var area=SystemParameters.WorkArea;
            double cx=Left+Width/2,cy=Top+Height/2;
            bool portrait=(next&1)!=0;
            Height=Math.Min(portrait?892:720,area.Height-36);
            Width=Math.Min(portrait?(Height-88)*.625+20:1010,area.Width-32);
            if(!double.IsNaN(cx))Left=Math.Max(area.Left,Math.Min(area.Right-Width,cx-Width/2));
            if(!double.IsNaN(cy))Top=Math.Max(area.Top,Math.Min(area.Bottom-Height,cy-Height/2));
        }
    }
    internal async void RefreshOrientation(){
        if(viewer==null||Failed||sampling||WindowState==WindowState.Minimized)return;
        sampling=true;
        try{
            var next=await host.PrimaryOrientation();
            if(viewer==null||Failed)return;
            if(next.Turns>=0||info.Turns<0)info=next;
            Apply(manual?turns:info.Turns<0?0:info.Turns);
        }catch(Exception){if(viewer!=null&&!Failed)status.Text="方向读取失败 · 可手动旋转";}
        finally{sampling=false;}
    }
    internal void Connect(PrimaryDisplay initial){
        info=initial;
        viewer=new Viewer(surface,Bridge.Machine,error=>{
            Failed=true;poll.Stop();status.Text="主屏连接失败，请关闭后重试。";status.ToolTip=error;
        },false,30,metrics=>{if(!Failed)status.ToolTip=metrics;},false,true);
        Apply(info.Turns<0?0:info.Turns);
        surface.Focus();poll.Start();
    }
    internal void BringBack(){
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();surface.Focus();
    }
}

sealed class LaunchChoice:PanelWindow {
    readonly CheckBox remember=VioStartup.Toggle("此应用以后使用兼容窗口");
    internal bool Remember {get{return remember.IsChecked==true;}}
    internal LaunchChoice(string label,string reason){
        remember.ToolTip="可在应用管理中恢复独立窗口。";
        var body=Stack(Text("改用 Android 主屏打开？",20,Ink,true),
            Gap(Text(label+" · "+reason,14,Muted),12),
            Gap(Box(Stack(Text("兼容窗口显示整个 Android 主屏。",14,Ink,true),
                Gap(Text("其他应用、桌面和通知也可能出现。所有兼容应用共用一个窗口，独立窗口保持不变。",13,Muted),6))),14),
            Gap(remember,16));
        Dialog("VioDroid",464,body,Actions("兼容启动"));
    }
}

sealed partial class Dashboard {
    CompatibilityWindow primary;
    internal async Task<PrimaryDisplay> PrimaryOrientation(){
        PrimaryDisplay info=null;
        await Work(()=>info=session.ReadPrimary());
        return info;
    }
    void ClosePrimary(){if(primary!=null)primary.Close();}
    async Task LaunchPrimary(string package,string disk,bool remember){
        if(primary!=null&&primary.Failed)ClosePrimary();
        if(primary==null&&WindowCount>=3)throw new IOException("请先关闭一个窗口。");
        await Work(()=>{session.Prepare(package,disk);session.StartPrimary(package);});
        if(primary==null){
            PrimaryDisplay initial;
            try{initial=await PrimaryOrientation();}catch(IOException){initial=new PrimaryDisplay(-1,false);}
            var window=new CompatibilityWindow(this);primary=window;
            window.Closed+=(s,e)=>{if(primary==window)primary=null;idle.Restart();trimmed=false;if(!busy&&!quitting)Render();};
            try{window.Show();window.Connect(initial);}catch{window.Close();throw;}
        }
        else primary.RefreshOrientation();
        primary.BringBack();idle.Restart();trimmed=false;
        if(remember)session.SetCompatibility(package,true);
        session.Record(package,"primary-requested");
    }
}
