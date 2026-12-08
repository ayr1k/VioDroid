using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Compiled only into the optional Violet desktop build. VioDroid alone owns
// the VM, command transport and data disk. Read only its last catalog snapshot.
partial class Shell {
    static VioContract.Request ApiAction(string args){
        if(args=="")return VioContract.Request.Make("show");
        if(args=="--start"||args=="--stop"||args=="--install-picker")return VioContract.Request.Make(args.Substring(2));
        string[] a=args.Split(' ');
        if(a.Length==3&&a[0]=="--open")return VioContract.Request.Make("open",a[1],a[2]);
        throw new ArgumentException("未知的 VioDroid 操作。");
    }
    async void VioRequest(string args){
        try{
            var req=ApiAction(args);
            if(VioContract.Validate(req)!=null)throw new InvalidDataException("无效的应用标识。");
            var r=await Task.Run(()=>VioContract.Send(req));
            if(r==null){
                // Cold launch always uses our private component directory.
                // Do not fall back after a write or an ambiguous response.
                string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"VioDroid","VioDroid.exe");
                if(!File.Exists(exe)||FileVersionInfo.GetVersionInfo(exe).FileMajorPart!=1)
                    throw new IOException("请先安装匹配的 VioDroid 1.0 组件。");
                using(var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)})){}
                return;
            }
            if(r.code!="accepted")throw new IOException(r.code=="busy"?"VioDroid 正在处理其他任务，请稍后重试。":
                r.code=="stale-disk"||r.code=="not-found"?"应用列表已过期，请启动并同步。":"接口不兼容，请更新 VioDroid。");
        }catch(Exception e){Error(e);}
    }
    static string VioState(VioContract.Reply r){
        if(r==null)return "管理器未连接   ·   可点击启动";
        if(r.code!="ok")return "组件版本不匹配";
        if(r.busy)return "正在处理请求…";
        switch(r.state){
            case "ready":return "运行中   ·   "+r.windows+" / 3 个窗口";
            case "unconfigured":return "尚未配置   ·   点击启动以设置";
            case "upgrade-required":return "需要升级系统";
            case "loading":case "starting":return "正在启动";
            case "paused":return "已暂停   ·   打开应用后唤醒";
            case "faulted":return "启动检查未通过，请打开管理器";
            case "stopped":return "已停止";
            case "exiting":return "正在退出";
            default:return "状态未知";
        }
    }
    FrameworkElement VioPage(){
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VioDroid");
        var status=T("正在连接管理器…",13,Muted);
        var pageBody=BuildVioBody(root,VioRequest,()=>Go(11),status);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        bool checking=false;
        string revision=ReadRevision(root);
        Action poll=async ()=>{
            if(checking||!pageBody.IsLoaded||page!=11)return;
            checking=true;
            try{
                var result=await Task.Run(()=>VioContract.Send(VioContract.Request.Make("status")));
                if(!pageBody.IsLoaded||page!=11)return;
                status.Text=VioState(result);
                if(result!=null&&!result.busy&&result.catalog!=revision&&ReadRevision(root)!=revision)Go(11);
            }catch(Exception){status.Text="暂时无法读取管理器状态";}
            finally{checking=false;}
        };
        timer.Tick+=(s,e)=>poll();
        pageBody.Loaded+=(s,e)=>{timer.Start();poll();};
        pageBody.Unloaded+=(s,e)=>timer.Stop();
        return pageBody;
    }
    static string ReadRevision(string root){
        try{
            string path=Path.Combine(root,"catalog-index.json");
            return File.Exists(path)&&new FileInfo(path).Length<1024?
                new JavaScriptSerializer().Deserialize<Map>(File.ReadAllText(path)).S("revision"):"";
        }catch(Exception){return "";}
    }
    static FrameworkElement VioBody(string root,Action<string> request,Action refresh){
        return BuildVioBody(root,request,refresh,T("Android 13",13,Muted));
    }
    static FrameworkElement BuildVioBody(string root,Action<string> request,Action refresh,TextBlock status){
        var head=Heading("VioDroid",Row(Btn("安装 APK",()=>request("--install-picker"),"\uE896"),Btn("打开管理器",()=>request(""),"\uE8A7",true).Space(8,0,0,0)));
        var controls=Row(Btn("启动并同步",()=>request("--start"),"\uE768"),Btn("停止环境",()=>request("--stop"),"\uE71A").Space(8,0,0,0));
        var summary=Box(Pair(Col(T("VioDroid OS 1.0",17,Ink,true),status.Space(0,5,0,0)),controls),White,14,16);
        var cards=Col();
        var title=Pair(T("上次同步的应用",17,Ink,true),Tool("重新读取列表","\uE72C",refresh));
        try{
            string index=Path.Combine(root,"catalog-index.json");
            var json=new JavaScriptSerializer{MaxJsonLength=16777216};
            if(File.Exists(index)&&new FileInfo(index).Length<1024){
                var header=json.Deserialize<Map>(File.ReadAllText(index));
                if(header.S("schema")!=""&&header.S("schema")!="1")throw new InvalidDataException();
                string disk=header.S("disk");
                if(!Regex.IsMatch(disk,@"\A[0-9a-f]{32}\z"))throw new InvalidDataException();
                string cache=Path.Combine(root,"apps-"+disk+".json");
                if(new FileInfo(cache).Length>16777216)throw new InvalidDataException();
                foreach(var item in json.Deserialize<Map[]>(File.ReadAllText(cache))){
                    string pkg=item.S("Package"),label=item.S("Label");
                    if(pkg.Length>220||!Regex.IsMatch(pkg,@"\A[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+\z"))continue;
                    var icon=AppBitmap(new Map{{"icon_png",item.S("Icon")}});
                    var logo=new Image{Source=icon,Width=40,Height=40,HorizontalAlignment=HorizontalAlignment.Left};
                    var left=Pair(logo,Col(T(label,16,Ink,true),T(pkg,12,Muted).Space(0,4,0,0)),54);
                    var button=Btn("打开",()=>request("--open "+pkg+" "+disk),"\uE768");
                    button.IsEnabled=item.S("Launchable")=="True";
                    cards.Children.Add(Box(Pair(left,button),White,14,14).Space(0,0,0,10));
                }
            }
            if(cards.Children.Count==0)cards.Children.Add(T("打开管理器安装 APK，或在同步完成后刷新此列表。",14,Muted));
        }catch(Exception){cards.Children.Clear();cards.Children.Add(T("应用缓存暂不可读，请在 VioDroid 中重新同步。",14,Muted));}
        return StackTop(Col(head,summary,title.Space(0,20,0,12)),Scroll(cards));
    }
}
