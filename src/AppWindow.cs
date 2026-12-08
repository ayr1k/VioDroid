using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

sealed class AppWindow:PanelWindow {
    readonly Session session;
    readonly Dashboard host;
    readonly DisplayBus bus;
    readonly Grid viewport=new Grid{Background=Brushes.Black,Focusable=true,FocusVisualStyle=null};
    readonly Image image=new Image{Stretch=Stretch.Uniform};
    readonly Border curtain;
    readonly StackPanel recovery;
    readonly CheckBox remember=VioStartup.Toggle("以后使用兼容窗口");
    readonly TextBlock reason=Text("",13,Muted);
    readonly System.Diagnostics.Stopwatch firstFrame=new System.Diagnostics.Stopwatch();
    bool noVideo,refreshSurface;
    int discarded,shown;
    string monitorNote;
    readonly System.Diagnostics.Stopwatch started=new System.Diagnostics.Stopwatch();
    bool placementTried;
    bool MayRestoreTask {get{return !placementTried&&started.IsRunning&&started.ElapsedMilliseconds<12000;}}
    int generation;
    internal bool Recovering {get;private set;}
    internal bool CanRecover {get{return !stopped&&!Recovering&&recovery.Visibility==Visibility.Visible;}}
    internal bool NeedsVideoReset {get{return noVideo;}}
    internal bool NeedsDiagnosis {get{return misses==1;}}
    readonly TextBlock caption=Text("正在打开应用…",15,Muted,true);
    readonly DispatcherTimer resizing=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
    readonly DispatcherTimer render=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(25)};
    readonly DispatcherTimer notice=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
    readonly TextBlock message=Text("",13,White);
    readonly HashSet<int> keys=new HashSet<int>();
    sealed class PendingInput {
        internal int Action,X,Y;
        internal bool Key,CtrlV;
        internal string Text;
    }
    readonly LinkedList<PendingInput> events=new LinkedList<PendingInput>();
    readonly TextBox ime=new TextBox{Width=1,Height=1,Opacity=0,IsHitTestVisible=false,IsUndoEnabled=false,
        HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,FocusVisualStyle=null};
    bool composing;
    int focusEpoch;
    DisplayBus.Slot slot;
    WriteableBitmap bitmap;
    bool stopped,painting,rescale,draining,drag,blocked;
    int misses,lastX,lastY,unchanged;
    public readonly string Package;
    internal bool Streaming {get{return Attached&&bitmap!=null&&!blocked&&WindowState!=WindowState.Minimized;}}
    internal bool Attached {get{return slot!=null&&!slot.Released;}}
    internal int Display {get{return Attached?slot.Display:0;}}
    public string CurrentPreset {get{return Session.Preset(viewport.ActualWidth,viewport.ActualHeight,slot==null?"":slot.Preset);}}
    internal AppWindow(Dashboard owner,Session runtime,AppEntry app){
        host=owner;session=runtime;bus=owner.Bus;Package=app.Package;Title=app.Label;Icon=Desktop.Icon(app,true);
        Width=460;Height=Math.Min(SystemParameters.WorkArea.Height-24,824);MinWidth=320;MinHeight=280;
        var title=Text(app.Label,20,Ink,true);title.TextAlignment=caption.TextAlignment=TextAlignment.Center;
        reason.TextAlignment=TextAlignment.Center;
        var retry=Button("重试独立窗口",()=>host.RecoverWindow(this,slot,false,false));
        var primary=Button("兼容启动",()=>host.RecoverWindow(this,slot,true,remember.IsChecked==true),true);
        var actions=Row(retry,Gap(primary,0,8));actions.HorizontalAlignment=HorizontalAlignment.Center;
        remember.ToolTip="可在应用管理中恢复独立窗口。";
        remember.HorizontalAlignment=HorizontalAlignment.Center;
        var warning=Text("兼容窗口会显示整个 Android 主屏，可能看到其他应用和通知。",12,Muted);
        warning.TextAlignment=TextAlignment.Center;warning.MaxWidth=288;
        recovery=Stack(reason,Gap(actions,18),Gap(remember,18),Gap(warning,10));
        recovery.Visibility=Visibility.Collapsed;
        if(runtime.Gpu){
            primary.Visibility=remember.Visibility=Visibility.Collapsed;
            warning.Text="需先停止环境并关闭 VirGL，才能使用兼容窗口。";
        }
        var center=Stack(Pic(Icon,72),Gap(title,14),Gap(caption,8),Gap(recovery,7));
        center.VerticalAlignment=VerticalAlignment.Center;
        curtain=Box(new ScrollViewer{Content=center,VerticalContentAlignment=VerticalAlignment.Center,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},Bg,16,0);
        var toast=Gap(Box(message,"#DC282033",10,8),12,12,12,14);
        toast.IsHitTestVisible=false;toast.VerticalAlignment=VerticalAlignment.Bottom;toast.Visibility=Visibility.Collapsed;
        notice.Tick+=(s,e)=>{notice.Stop();toast.Visibility=Visibility.Collapsed;};
        viewport.Children.Add(ime);viewport.Children.Add(image);viewport.Children.Add(curtain);viewport.Children.Add(toast);Content=viewport;
        SourceInitialized+=(s,e)=>TaskIdentity.Assign(this,Package);
        Closed+=(s,e)=>{
            Release();stopped=true;render.Stop();notice.Stop();resizing.Stop();events.Clear();image.Source=bitmap=null;
            var old=slot;slot=null;if(old!=null)host.ReleaseDisplay(old);
        };
        Deactivated+=(s,e)=>{focusEpoch++;composing=false;Release();};
        Activated+=(s,e)=>ime.Focus();
        StateChanged+=(s,e)=>{
            if(WindowState==WindowState.Minimized){render.Stop();Release();resizing.Stop();}
            else if(Attached&&!noVideo){firstFrame.Restart();render.Start();Schedule();}
        };
        viewport.SizeChanged+=(s,e)=>Schedule();
        resizing.Tick+=(s,e)=>{resizing.Stop();rescale=true;};
        render.Tick+=(s,e)=>PaintFrame();
        viewport.MouseLeftButtonDown+=(s,e)=>{
            if(!Streaming)return;
            ime.Focus();
            if(PointEvent(0,e.GetPosition(viewport))){drag=true;viewport.CaptureMouse();e.Handled=true;}
        };
        viewport.MouseMove+=(s,e)=>{if(drag)PointEvent(2,e.GetPosition(viewport));};
        viewport.MouseLeftButtonUp+=(s,e)=>{if(drag){PointEvent(1,e.GetPosition(viewport));drag=false;viewport.ReleaseMouseCapture();}};
        viewport.LostMouseCapture+=(s,e)=>{if(drag){drag=false;Queue(false,3,lastX,lastY);}};
        viewport.MouseRightButtonUp+=(s,e)=>TapKey(4);
        viewport.MouseWheel+=(s,e)=>{
            if(drag||!Streaming)return;
            Point p=e.GetPosition(viewport);
            if(PointEvent(0,p)){
                drag=true;
                for(int j=1;j<=6;j++)PointEvent(j==6?1:2,new Point(p.X,p.Y+Math.Sign(e.Delta)*j*14));
                drag=false;
            }
        };
        PreviewKeyDown+=Down;
        PreviewKeyUp+=(s,e)=>{int k=Code(e.Key);if(keys.Remove(k)){Queue(true,1,k,Meta(Keyboard.Modifiers,Keyboard.IsKeyToggled(Key.CapsLock)));e.Handled=true;}};
        InputMethod.SetIsInputMethodEnabled(ime,true);
        TextCompositionManager.AddPreviewTextInputStartHandler(ime,(s,e)=>composing=true);
        PreviewTextInput+=(s,e)=>{
            composing=false;
            if(!Streaming||!ime.IsKeyboardFocusWithin||string.IsNullOrEmpty(e.Text))return;
            e.Handled=true;
            if(e.Text.Any(c=>!char.IsControl(c)))Paste(e.Text,false);
            ime.Clear();
        };
        // Never let the invisible editor handle clipboard commands itself.
        CommandManager.AddPreviewExecutedHandler(ime,(s,e)=>{
            if(e.Command==ApplicationCommands.Paste||e.Command==ApplicationCommands.Copy||e.Command==ApplicationCommands.Cut)e.Handled=true;
        });
        AllowDrop=session.Options.Drop;
        Drop+=DropFile;
    }
    internal void Hint(string text){
        if(stopped)return;message.Text=text;((Border)message.Parent).Visibility=Visibility.Visible;notice.Stop();notice.Start();
    }
    async void DropFile(object sender,DragEventArgs e){
        var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
        if(paths==null||paths.Length!=1||!Streaming||!session.Options.Drop){Hint("请一次拖入一个文件。");return;}
        if(MessageBox.Show(this,"将文件复制到 Android 共享下载目录？\n"+System.IO.Path.GetFileName(paths[0]),"文件互通",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        try{string path="";await host.Work(()=>path=session.Push(paths[0]));Hint("已复制到 "+path);}catch(Exception ex){Hint(ex.Message);}
    }
    internal static bool PasteGesture(Key key,ModifierKeys mod){
        return key==Key.V&&(mod==ModifierKeys.Control||mod==(ModifierKeys.Control|ModifierKeys.Shift))||
            key==Key.Insert&&mod==ModifierKeys.Shift;
    }
    internal static int Meta(ModifierKeys mod,bool caps){
        return ((mod&ModifierKeys.Control)!=0?0x1000:0)|((mod&ModifierKeys.Shift)!=0?1:0)|(caps?0x100000:0);
    }
    void Down(object sender,KeyEventArgs e){
        if(!Streaming||!ime.IsKeyboardFocusWithin)return;
        var mod=Keyboard.Modifiers;
        if(PasteGesture(e.Key,mod)){
            e.Handled=true;if(e.IsRepeat)return;
            try{
                if(!host.CanSendText(this))return;
                Paste(Clipboard.GetText(),e.Key==Key.V&&mod==ModifierKeys.Control);
            }catch(Exception ex){Hint(ex.Message);}
            return;
        }
        if(mod==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.C){
            e.Handled=true;if(!e.IsRepeat)Copy();return;
        }
        if((mod&ModifierKeys.Alt)!=0||e.Key==Key.ImeProcessed||e.Key==Key.System)return;
        if(composing){if(e.Key==Key.Escape)composing=false;return;}
        int code=Code(e.Key);if(code==0)return;
        e.Handled=true;
        bool first=keys.Add(code);
        if(first||e.IsRepeat)Queue(true,0,code,Meta(mod,Keyboard.IsKeyToggled(Key.CapsLock)));
    }
    async void Copy(){
        try{string text=null;await host.Work(()=>text=session.ReceiveText());if(string.IsNullOrEmpty(text))Hint("Android 剪贴板为空。");else{Clipboard.SetText(text);Hint("已复制 Android 剪贴板文本。");}}
        catch(Exception e){Hint(e.Message);}
    }
    void Paste(string text,bool ctrlV){
        if(string.IsNullOrEmpty(text)){Hint("Windows 剪贴板中没有文本。");return;}
        if(!Streaming||!host.CanSendText(this)||!Streaming||!IsActive)return;
        int epoch=focusEpoch;
        Queue(false,0,epoch,0,text,ctrlV);
    }
    static int Code(Key k){
        if(k>=Key.A&&k<=Key.Z)return 29+(k-Key.A);
        if(k>=Key.NumPad0&&k<=Key.NumPad9)return 7+(k-Key.NumPad0);
        if(k>=Key.D0&&k<=Key.D9)return 7+(k-Key.D0);
        switch(k){
            case Key.Escape:return 4;case Key.Return:return 66;case Key.Space:return 62;case Key.Tab:return 61;
            case Key.Left:return 21;case Key.Up:return 19;case Key.Right:return 22;case Key.Down:return 20;
            case Key.Back:return 67;case Key.Delete:return 112;case Key.LeftShift:case Key.RightShift:return 59;
            case Key.LeftCtrl:case Key.RightCtrl:return 113;case Key.OemPeriod:return 56;case Key.OemComma:return 55;
            case Key.OemQuestion:return 76;case Key.OemMinus:return 69;case Key.OemPlus:return 70;
            case Key.OemSemicolon:return 74;case Key.OemQuotes:return 75;case Key.OemBackslash:case Key.OemPipe:return 73;
            case Key.OemOpenBrackets:return 71;case Key.OemCloseBrackets:return 72;
            default:return 0;
        }
    }
    void Release(){
        foreach(int code in keys)Queue(true,1,code,0);keys.Clear();
        if(drag){drag=false;Queue(false,3,lastX,lastY);viewport.ReleaseMouseCapture();}
    }
    void TapKey(int code){if(Streaming){Queue(true,0,code,0);Queue(true,1,code,0);}}
    bool PointEvent(int action,Point p){
        int x,y;
        if(!Attached||!Viewer.MapPoint(p,viewport.ActualWidth,viewport.ActualHeight,slot.Width,slot.Height,drag,out x,out y))return false;
        lastX=x*(slot.Width-1)/32767;lastY=y*(slot.Height-1)/32767;
        Queue(false,action,lastX,lastY);return true;
    }
    async void Queue(bool key,int action,int x,int y,string text=null,bool ctrlV=false){
        if(stopped||!Attached||blocked)return;
        if(!key&&action==2&&events.Count>0&&events.Last.Value.Action==2)events.RemoveLast();
        if(unchanged>=5){unchanged=0;render.Interval=TimeSpan.FromMilliseconds(17);}
        events.AddLast(new PendingInput{Key=key,Action=action,X=x,Y=y,Text=text,CtrlV=ctrlV});
        if(draining)return;
        draining=true;
        try{
            while(!stopped&&events.Count>0){
                var a=events.First.Value;events.RemoveFirst();var dest=slot;
                if(a.Text!=null){
                    if(a.X==focusEpoch&&Streaming&&IsActive)
                        await Task.Run(()=>bus.Paste(dest,a.Text,a.CtrlV));
                }else await Task.Run(()=>bus.Input(dest,a.Key,a.Action,a.X,a.Y));
            }
        }catch(Exception e){if(!stopped){events.Clear();Hint(e.Message);}}
        finally{draining=false;}
    }
    internal void BringBack(){if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();ime.Focus();Schedule();}
    internal void Connect(DisplayBus.Slot port){
        if(stopped){host.ReleaseDisplay(port);return;}
        slot=port;started.Restart();firstFrame.Restart();ime.Focus();if(WindowState!=WindowState.Minimized)render.Start();Schedule();
    }
    void Schedule(){if(Attached&&!stopped){resizing.Stop();resizing.Start();}}
    internal static bool Allowed(string current,string requested){
        return current==requested||current=="com.android.permissioncontroller"||current=="com.google.android.permissioncontroller"||current=="com.android.packageinstaller"||
            current=="com.android.documentsui"||current=="com.google.android.documentsui";
    }
    void Block(){
        if(blocked)return;
        events.Clear();Release();blocked=true;generation++;discarded=0;
        render.Interval=TimeSpan.FromMilliseconds(240);
    }
    void OfferRecovery(string text){
        if(stopped)return;
        Block();caption.Text="独立窗口暂时不可用";
        reason.Text=text;
        curtain.Visibility=recovery.Visibility=Visibility.Visible;
        string detail=(slot==null?"尚未连接":slot.Trace)+(monitorNote==null?"":" · "+monitorNote)+" · 已显示 "+shown+" 帧 · 暂停期间收到 "+discarded+" 帧";
        session.Record(Package,"display-error",text,detail);
    }
    internal void BeginRetry(){
        Recovering=true;recovery.Visibility=Visibility.Collapsed;
        caption.Text="正在重新打开应用…";
    }
    internal void EndRetry(string error){
        Recovering=false;
        if(stopped)return;
        if(error!=null){OfferRecovery(error);return;}
        noVideo=false;image.Source=bitmap=null;
        if(misses<2)misses=2;
        Observe(ScreenState.Owned);
        ime.Focus();render.Start();
    }
    internal void Observe(ScreenState state,string evidence=null){
        if(!Attached||stopped||Recovering||noVideo)return;
        if(state==ScreenState.Owned){
            if(!blocked)return;
            if(CanRecover||misses>=2)session.Record(Package,"display-confirmed");
            // If the guest is now static, ask for a fresh surface rather than
            // reusing any frame received before ownership was confirmed.
            refreshSurface=discarded>0||painting;
            if(refreshSurface)image.Source=bitmap=null;
            misses=0;blocked=false;generation++;firstFrame.Restart();monitorNote=null;
            render.Interval=TimeSpan.FromMilliseconds(25);
            recovery.Visibility=Visibility.Collapsed;
            caption.Text="正在连接应用画面…";
            if(bitmap!=null)curtain.Visibility=Visibility.Collapsed;
            return;
        }
        Block();
        monitorNote=evidence;
        if(state==ScreenState.Primary&&MayRestoreTask&&!host.PrimaryOpen){
            placementTried=true;
            caption.Text="正在将应用移回独立窗口…";curtain.Visibility=Visibility.Visible;
            host.RestoreTask(this,slot);
            return;
        }
        // A single ambiguous poll freezes the last verified frame and input.
        // Never paint the new foreground until this display is verified again.
        if(++misses==1){
            if(state==ScreenState.Unknown||state==ScreenState.Unavailable)return;
            caption.Text="正在确认应用窗口…";curtain.Visibility=Visibility.Visible;
        }else if(misses==2||((state==ScreenState.Primary||state==ScreenState.Elsewhere)&&reason.Text!=Session.ScreenNote(state))){
            OfferRecovery(shown==0&&painting&&state==ScreenState.Background?
                "正在等待独立显示服务返回首帧":Session.ScreenNote(state));
        }
    }
    internal static string FrameProblem(Exception error,DisplayBus.Slot port){
        if(error is DisplayBus.CaptureError)return error.Message;
        string stage=port==null?"连接":port.Stage;
        var socket=error.GetBaseException() as System.Net.Sockets.SocketException;
        string cause=socket!=null?(socket.SocketErrorCode==System.Net.Sockets.SocketError.TimedOut?"超时":"套接字错误 "+socket.ErrorCode):
            error is System.IO.EndOfStreamException?"通道提前关闭":
            error is System.IO.InvalidDataException?"数据格式异常":error.GetType().Name;
        return "独立显示中断（"+stage+"，"+cause+"）";
    }
    void CheckFirstResponse(DisplayBus.Slot screen){
        if(screen.Frames==0&&firstFrame.ElapsedMilliseconds>=8000&&!noVideo)
            VideoFailed("Android 显示服务持续返回空帧");
    }
    void VideoFailed(string text){
        noVideo=true;render.Stop();OfferRecovery(text);
    }
    async void PaintFrame(){
        if(stopped||painting||WindowState==WindowState.Minimized||noVideo)return;
        if(!Attached){VideoFailed("显示通道已断开");return;}
        if(Recovering)return;
        painting=true;
        try{
            int epoch=generation;
            var screen=slot;
            if(blocked){
                int received=await Task.Run(()=>bus.Frame(screen,true));
                if(!stopped&&blocked&&epoch==generation){
                    if(received>0){
                        discarded++;
                        if(discarded==1&&reason.Text=="正在等待独立显示服务返回首帧")
                            OfferRecovery("已收到画面，仍需确认独立窗口归属");
                    }else CheckFirstResponse(screen);
                }
                return;
            }
            string preset=CurrentPreset;bool change=refreshSurface||(rescale&&!drag&&!draining&&preset!=screen.Preset);
            refreshSurface=false;
            if(!drag&&!draining)rescale=false;
            int stride=await Task.Run(()=>{if(change)bus.Configure(screen,preset);return bus.Frame(screen);});
            if(stopped||screen.Released||WindowState==WindowState.Minimized||blocked||generation!=epoch)return;
            if(change){image.Source=bitmap=null;firstFrame.Restart();}
            if(stride==0){
                if(bitmap==null&&firstFrame.ElapsedMilliseconds>=8000){
                    if(screen.Frames==0)CheckFirstResponse(screen);else VideoFailed("Android 尚未传回新画面");
                    return;
                }
                if(++unchanged>=5)render.Interval=TimeSpan.FromMilliseconds(IsActive?38:180);
                return;
            }
            unchanged=0;
            if(bitmap==null||bitmap.PixelWidth!=screen.Width||bitmap.PixelHeight!=screen.Height)
                image.Source=bitmap=new WriteableBitmap(screen.Width,screen.Height,96,96,PixelFormats.Bgra32,null);
            bitmap.WritePixels(new Int32Rect(0,0,screen.Width,screen.Height),screen.Buffer,stride,0);
            shown++;curtain.Visibility=Visibility.Collapsed;
            render.Interval=TimeSpan.FromMilliseconds(IsActive?17:80);
        }catch(Exception e){if(!stopped)VideoFailed(FrameProblem(e,slot));}
        finally{painting=false;}
    }
}
