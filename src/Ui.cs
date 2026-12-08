using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Linq;
using Microsoft.Win32;

class PanelWindow:Window {
    protected const string Purple="#6942E8",Muted="#706B83",Ink="#221E35",White="#FFFFFF",Soft="#EFEAFF",Bg="#F7F6FC";
    internal static Brush Paint(string hex){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);b.Freeze();return b;}
    protected static TextBlock Text(string s,double size=14,string color=Ink,bool bold=false){
        return new TextBlock{Text=s,FontSize=size,Foreground=Paint(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    }
    protected static StackPanel Stack(params UIElement[] items){
        var p=new StackPanel();foreach(var item in items)p.Children.Add(item);return p;
    }
    protected static StackPanel Row(params UIElement[] items){
        var p=Stack(items);p.Orientation=Orientation.Horizontal;p.VerticalAlignment=VerticalAlignment.Center;return p;
    }
    protected static T Gap<T>(T f,double top=0,double left=0,double right=0,double bottom=0) where T:FrameworkElement {
        f.Margin=new Thickness(left,top,right,bottom);return f;
    }
    protected static DockPanel Pair(UIElement a,UIElement b){
        var p=new DockPanel();DockPanel.SetDock(b,Dock.Right);p.Children.Add(b);p.Children.Add(a);return p;
    }
    protected static Border Box(UIElement body,string color=White,double padding=18,double radius=15){
        return new Border{Background=Paint(color),Child=body,Padding=new Thickness(padding),CornerRadius=new CornerRadius(radius)};
    }
    protected static Button Button(string title,Action act,bool primary=false){
        var button=new Button{Content=title,Background=Paint(primary?Purple:Soft),Foreground=Paint(primary?White:Purple),FontSize=14,
            FontWeight=FontWeights.SemiBold,Cursor=Cursors.Hand,Padding=new Thickness(16,10,16,10),VerticalAlignment=VerticalAlignment.Center};
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var label=new FrameworkElementFactory(typeof(ContentPresenter));
        label.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);border.AppendChild(label);
        var tpl=new ControlTemplate(typeof(Button)){VisualTree=border};
        foreach(var item in new[]{Tuple.Create(UIElement.IsMouseOverProperty,true,.84),Tuple.Create(ButtonBase.IsPressedProperty,true,.65),Tuple.Create(UIElement.IsEnabledProperty,false,.4)}){
            var t=new Trigger{Property=item.Item1,Value=item.Item2};t.Setters.Add(new Setter(UIElement.OpacityProperty,item.Item3));tpl.Triggers.Add(t);
        }
        button.Template=tpl;button.Click+=(s,e)=>act();return button;
    }
    protected static Image Pic(ImageSource source,double size){return new Image{Source=source,Width=size,Height=size,Stretch=Stretch.Uniform};}
    protected PanelWindow(){
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=14;Background=Paint(Bg);Foreground=Paint(Ink);
        Icon=Desktop.Logo;WindowStartupLocation=WindowStartupLocation.CenterScreen;UseLayoutRounding=true;
    }
    protected void Dialog(string title,double width,FrameworkElement body,UIElement actions){
        Title=title;Width=width;MaxHeight=Math.Min(780,SystemParameters.WorkArea.Height-30);ResizeMode=ResizeMode.NoResize;
        SizeToContent=SizeToContent.Height;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var p=new DockPanel();DockPanel.SetDock(actions,Dock.Bottom);p.Children.Add(actions);
        p.Children.Add(new ScrollViewer{Content=body,FocusVisualStyle=null,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        Content=Box(p,Bg,25,0);
    }
    protected UIElement Actions(string yes){
        var p=Row(Button("取消",()=>DialogResult=false),Gap(Button(yes,()=>DialogResult=true,true),0,10));
        p.HorizontalAlignment=HorizontalAlignment.Right;return Gap(p,22);
    }
    internal static string Choose(string filter,string previous){
        var dialog=new OpenFileDialog{Filter=filter,CheckFileExists=true,Multiselect=false};
        if(File.Exists(previous))dialog.InitialDirectory=Path.GetDirectoryName(previous);
        return dialog.ShowDialog()==true?dialog.FileName:null;
    }
}

sealed class Setup:PanelWindow {
    readonly TextBox iso=new TextBox(),qemu=new TextBox();
    readonly CheckBox net=new CheckBox{Content="允许 Android 通过 NAT 访问网络"};
    public string Iso {get{return Convert.ToString(iso.Tag);}}
    public string Qemu {get{return Convert.ToString(qemu.Tag);}}
    public bool Net {get{return net.IsChecked==true;}}
    static void PathField(TextBox field,string value){
        field.Tag=value;field.Text=string.IsNullOrEmpty(value)?"尚未选择":Path.GetFileName(value);field.ToolTip=value;
    }
    FrameworkElement Field(string title,TextBox field,string filter){
        field.IsReadOnly=true;field.Padding=new Thickness(10,9,10,9);field.BorderBrush=Paint("#E1DCF3");field.FontSize=12;
        return Stack(Text(title,14,Ink,true),Gap(Pair(field,Gap(Button("浏览",()=>{var file=Choose(filter,Convert.ToString(field.Tag));if(file!=null)PathField(field,file);}),0,10)),8));
    }
    readonly CheckBox gpu=new CheckBox{Content="VirGL 图形加速（实验）"};
    readonly CheckBox audio=new CheckBox{Content="允许应用播放声音"};
    readonly CheckBox notify=new CheckBox{Content="接收通知提醒，仅显示应用名称"};
    readonly CheckBox clipboard=new CheckBox{Content="文本互通与 Windows 输入法（共用 Android 剪贴板）"};
    readonly CheckBox drop=new CheckBox{Content="拖入文件到 Android 下载目录"};
    readonly ComboBox idle=new ComboBox{ItemsSource=new[]{"保持后台运行","空闲 5 分钟后暂停","空闲 15 分钟后暂停"},Padding=new Thickness(8,5,8,5)};
    public Features Features {get{return new Features{Gpu=gpu.IsChecked==true,Audio=audio.IsChecked==true,Notify=notify.IsChecked==true,
        Clipboard=clipboard.IsChecked==true,Drop=drop.IsChecked==true,Idle=idle.SelectedIndex==1?5:idle.SelectedIndex==2?15:0};}}
    internal Setup(Session session,bool start){
        var opts=session.Options;
        gpu.IsChecked=opts.Gpu;audio.IsChecked=opts.Audio;notify.IsChecked=opts.Notify;clipboard.IsChecked=opts.Clipboard;drop.IsChecked=opts.Drop;
        idle.SelectedIndex=opts.Idle==5?1:opts.Idle==15?2:0;idle.IsEnabled=!opts.Notify;
        notify.Click+=(s,e)=>idle.IsEnabled=notify.IsChecked!=true;
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var violet=Path.Combine(local,"Violet");
        var installed=Path.Combine(local,"Programs","Violet");
        var candidates=new[]{Bridge.Qemu,Path.Combine(installed,@"runtime\qemu\qemu-system-x86_64.exe"),Path.Combine(Bridge.Bin,@"runtime\qemu\qemu-system-x86_64.exe"),
            Path.Combine(violet,@"runtime\qemu\qemu-system-x86_64.exe"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"qemu\qemu-system-x86_64.exe")};
        PathField(qemu,candidates.FirstOrDefault(File.Exists));
        var files=new[]{session.SavedIso,session.BaseImage,session.SavedIso+".original",Path.Combine(installed,"data","images",Session.Iso),Path.Combine(violet,"images",Session.Iso),Path.Combine(violet,"data","images",Session.Iso)};
        PathField(iso,files.FirstOrDefault(File.Exists));
        net.IsChecked=session.Online;
        var content=Stack(Text("VioDroid OS 1.0 R4",24,Ink,true),
            Gap(Text("升级独立显示服务，保留应用和数据盘。可直接使用原镜像，升级前请预留 2.3 GiB 空间。",14,Muted),8),
            Gap(Box(Stack(Field("Android 13  ·  Bliss OS 16.9.7 或 VioDroid OS 0.5 / 1.0",iso,"Android 13 镜像|*.iso"),
            Gap(Field("QEMU  ·  请选择可信安装目录内的程序",qemu,"QEMU x64|qemu-system-x86_64.exe"),18))),18),
            Gap(Text("2 核 CPU   ·   3 GiB 内存   ·   16 GiB 动态数据盘",14,Purple,true),18),
            Gap(Box(Stack(net,Gap(Row(audio,Gap(gpu,0,16)),12),Gap(Text("联网后应用可访问互联网、主机和局域网。图形异常时请关闭 VirGL。",12,Muted),8))),12),
            Gap(Box(Stack(Text("Windows 互通",15,Ink,true),Gap(notify,11),Gap(clipboard,11),Gap(drop,11))),12),
            Gap(Pair(Text("无窗口时",14,Ink,true),idle),15),
            Gap(Text("播放期间或开启通知时保持运行。暂停会保留内存，并停止后台任务。",12,Muted),7));
        Dialog("环境设置",540,content,Actions(start?"保存并启动":"保存配置"));
    }
}

sealed class ConfirmApk:PanelWindow {
    readonly CheckBox link=new CheckBox{Content="在桌面创建带 VioDroid 角标的快捷方式",IsChecked=true};
    internal bool Link {get{return link.IsChecked==true;}}
    internal ConfirmApk(Apk apk,bool update,AndroidDevice device=null){
        string permissions=apk.Permissions.Count==0?"未读取到权限声明":string.Join("\n",apk.Permissions.Distinct().Take(12));
        var sha=Text("SHA-256    "+apk.Digest.Substring(0,16)+"…",12,Muted);sha.ToolTip=apk.Digest;
        var meta=Stack(Text(apk.Title,20,Ink,true),Gap(Text(apk.Package,13,Muted),4),
            Gap(Text((string.IsNullOrEmpty(apk.Version)?"版本未标注":apk.Version)+"    ·    "+(apk.Bytes<1048576?Math.Max(1,apk.Bytes/1024)+" KiB":(apk.Bytes/1048576.0).ToString("0.##")+" MiB"),13,Muted),5),
            Gap(Text(apk.Architectures,13,Purple,true),8),Gap(Text(AndroidDevice.Describe(apk.Abis,device),13,Muted),8),Gap(sha,8));
        var body=Stack(Text(update?"更新应用":"安装应用",24,Ink,true),Gap(Box(meta),16),Gap(Text("声明的权限  ·  最多展示 12 项",14,Ink,true),15),
            Gap(Text(permissions,13,Muted),6),Gap(link,18),
            Gap(Text("请只安装可信的 APK。签名由 Android 在安装时校验。仅包含 ARM 原生库的应用可能无法启动。",13,Muted),10));
        Dialog("VioDroid",496,body,Actions(update?"更新":"安装"));
    }
}
