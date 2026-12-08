using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed class AppResult {
    public string State {get;set;}
    public bool Primary {get;set;}
    public string Reason {get;set;}
    public string Evidence {get;set;}
    public string Updated {get;set;}
    public string Label {
        get{
            switch(State){
                case "installed":return "安装已确认";
                case "display-confirmed":return "已确认进入独立显示屏";
                case "display-error":return Reason??"未能确认独立显示屏上的活动";
                case "primary-requested":return "已请求在 Android 主屏打开"+(string.IsNullOrEmpty(Reason)?"":"。上次独立窗口记录为 "+Reason);
                case "environment-error":return "环境或显示连接未就绪";
                default:return "尚未记录";
            }
        }
    }
}

sealed partial class Session {
    internal string CatalogRevision="";
    internal Dictionary<string,AppResult> History=new Dictionary<string,AppResult>();
    string HistoryFile {get{return Path.Combine(Bridge.Root,"results-"+Disk+".json");}}
    internal void ReadHistory(){
        History.Clear();
        if(Disk==""||!File.Exists(HistoryFile)||new FileInfo(HistoryFile).Length>1048576)return;
        try{
            var saved=Bridge.Json.Deserialize<Dictionary<string,AppResult>>(File.ReadAllText(HistoryFile));
            foreach(var app in Apps)if(saved.ContainsKey(app.Package)&&saved[app.Package]!=null)History[app.Package]=saved[app.Package];
        }catch(Exception){History.Clear();}
    }
    internal bool UsesPrimary(string package){
        AppResult result;
        return History.TryGetValue(package,out result)&&result.Primary;
    }
    internal void SetCompatibility(string package,bool use){
        if(!AppEntry.Disk(Disk)||!Apps.Any(a=>a.Package==package))return;
        AppResult result;
        if(!History.TryGetValue(package,out result))History[package]=result=new AppResult();
        result.Primary=use;SaveHistory();
    }
    internal void Record(string package,string state,string reason=null,string evidence=null){
        if(!AppEntry.Disk(Disk)||!Apps.Any(a=>a.Package==package))return;
        AppResult previous;
        if(state=="primary-requested"&&History.TryGetValue(package,out previous)){
            reason=previous.Reason;evidence=previous.Evidence;
        }
        History[package]=new AppResult{State=state,Reason=reason,Evidence=evidence,Primary=UsesPrimary(package),Updated=DateTime.UtcNow.ToString("u")};
        SaveHistory();
    }
    void SaveHistory(){
        try{Bridge.Save(HistoryFile,History);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal void PruneHistory(){
        var known=new HashSet<string>(Apps.Select(a=>a.Package));
        foreach(string key in History.Keys.Where(k=>!known.Contains(k)).ToArray())History.Remove(key);
        SaveHistory();
    }
    internal Map AppOperation(string operation,string package,string expected){
        if(!AppEntry.Valid(package)||!AppEntry.Disk(expected)||expected!=Disk||
            (operation!="app_info"&&operation!="app_stop"&&operation!="app_remove"))
            throw new IOException("应用或操作标识已失效。");
        Ensure(expected);
        if(operation!="app_info")Catalog();
        if(!Apps.Any(app=>app.Package==package))throw new IOException("此应用已不在当前用户应用列表中。");
        var args=new Map{{"name",name},{"package",package},{"if_disk_id",expected},{"if_birth",Birth}};
        if(operation=="app_remove")args["confirm"]=package;
        var data=call(operation,args);
        if(operation=="app_remove"){
            Catalog();
            if(Apps.Any(a=>a.Package==package))throw new IOException("卸载后仍检测到此应用，请刷新列表。");
        }
        return data;
    }
}

sealed partial class Dashboard {
    internal VioContract.Reply Handle(VioContract.Request request){
        var reply=new VioContract.Reply{version="1.1.8",startup=RefreshLogin(),disk=session.Disk,windows=WindowCount,busy=busy,
            catalog=session.CatalogRevision,capabilities=new[]{"status","show","start","stop","open","shortcut","install-picker","startup-on","startup-off"},
            state=quitting?"exiting":!loaded?"loading":session.Disk==""?"unconfigured":!session.IsOS?"upgrade-required":
                session.Paused?"paused":session.Birth==""?"stopped":session.Ready?"ready":session.StartFailed?"faulted":"starting"};
        string invalid=VioContract.Validate(request);
        if(invalid!=null){reply.code=invalid;return reply;}
        if(request.action=="status"){reply.code="ok";return reply;}
        if(quitting||(!loaded&&request.action!="show")||(busy&&request.action!="show")){reply.code="busy";return reply;}
        if(request.action=="startup-on"||request.action=="startup-off"){
            try{VioStartup.Set(LoginPath,request.action=="startup-on");reply.code="accepted";}
            catch(Exception){reply.code="startup-error";}
            reply.startup=RefreshLogin();return reply;
        }
        string[] args;
        switch(request.action){
            case "show":args=new string[0];break;
            case "shortcut":reply.code=session.CreateShortcut(request.package,request.disk);return reply;
            case "open":
                if(request.disk!=session.Disk){reply.code="stale-disk";return reply;}
                if(!session.Apps.Any(a=>a.Package==request.package&&a.Launchable)){reply.code="not-found";return reply;}
                args=new[]{"--open",request.package,request.disk};break;
            case "stop":case "start":case "install-picker":args=new[]{"--"+request.action};break;
            default:reply.code="invalid";return reply;
        }
        // Return before a modal confirmation opens. The caller polls status for completion.
        Dispatcher.BeginInvoke(new Action(()=>Request(args)));
        reply.code="accepted";return reply;
    }
    async Task Manage(AppEntry app){
        string disk=session.Disk;Map info=null;
        if(!session.Ready&&MessageBox.Show(this,"需要启动 Android 才能读取版本与进程信息。继续吗？","管理应用",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        await Work(()=>info=session.AppOperation("app_info",app.Package,disk));
        AppResult result;session.History.TryGetValue(app.Package,out result);
        var dialog=new AppDetails(app,info,result){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        if(dialog.SaveMode){
            session.SetCompatibility(app.Package,dialog.UsePrimary);
            return;
        }
        bool uninstall=dialog.Remove;
        string prompt=uninstall?"卸载 "+app.Label+" 并删除它在 Android 中的应用数据？此操作无法撤销。":"强制停止 "+app.Label+"？未保存的内容可能丢失。";
        if(MessageBox.Show(this,prompt,"VioDroid",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await Work(()=>session.AppOperation(uninstall?"app_remove":"app_stop",app.Package,disk));
        AppWindow window;if(windows.TryGetValue(app.Package,out window))window.Close();
        if(uninstall){
            try{Desktop.RemoveOwned(HomeFolder,app.Package,disk);}
            catch(Exception){MessageBox.Show(this,"应用已卸载，桌面快捷方式请手动清理。","VioDroid");}
        }
    }
    async Task SystemPanel(){
        var panel=new RuntimeDetails(session){Owner=this};
        if(panel.ShowDialog()!=true)return;
        if(MessageBox.Show(this,"恢复升级前的系统镜像及设置？应用数据盘不会回退。完成后请使用对应的旧版管理器。","恢复系统",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await Work(session.UndoUpgrade);
        MessageBox.Show(this,"已恢复上一版镜像和设置。请从托盘退出后再打开旧版管理器。","恢复完成");
    }
}

sealed class AppDetails:PanelWindow {
    internal bool Remove,SaveMode,UsePrimary;
    internal AppDetails(AppEntry app,Map info,AppResult result){
        string abi=info.S("primary_abi");if(string.IsNullOrWhiteSpace(abi))abi="未声明";
        var icon=Gap(Pic(Desktop.Icon(app,false),48),0,0,14);
        var header=new DockPanel();header.Children.Add(icon);
        header.Children.Add(Stack(Text(app.Label,20,Ink,true),Gap(Text(app.Package,12,Muted),4)));
        var body=Stack(header,
            Gap(Box(Stack(Text("版本  "+info.S("version")+"   ·   目标 SDK  "+info.S("target_sdk"),15,Ink,true),
            Gap(Text("原生架构  "+abi+"   ·   "+(info.S("process_running")=="True"?"进程运行中":"进程已停止"),14,Muted),9))),18),
            Gap(Text("最近一次兼容性记录",14,Ink,true),16),Gap(Text(result==null?"暂无记录":result.Label+"  ·  "+result.Updated,13,Muted),6));
        if(result!=null&&!string.IsNullOrEmpty(result.Evidence)){
            var summary=Text(result.Evidence,12,Muted);
            Button copy=null;
            copy=Button("复制诊断",()=>{
                try{
                    Clipboard.SetText("VioDroid 1.1.8 · "+app.Package+" · "+info.S("version")+"\n"+result.Updated+" · "+result.Label+"\n"+result.Evidence);
                    copy.Content="已复制";
                }catch(System.Runtime.InteropServices.ExternalException){copy.Content="请重试";}
            });
            body.Children.Add(Gap(Box(Pair(summary,Gap(copy,0,8)),White,12,10),10));
        }
        var mode=VioStartup.Toggle("使用 Android 主屏兼容窗口");
        mode.ToolTip="下次启动时生效。兼容窗口显示整个 Android 主屏。";
        mode.IsChecked=result!=null&&result.Primary;
        body.Children.Add(Gap(mode,18));
        body.Children.Add(Gap(Text("下次启动时生效。兼容应用共用一个主屏，可能看到其他应用和通知。",12,Muted),7));
        var buttons=Row(Button("保存",()=>{SaveMode=true;UsePrimary=mode.IsChecked==true;DialogResult=true;},true),Gap(Button("强制停止",()=>DialogResult=true),0,8),
            Gap(Button("卸载应用",()=>{Remove=true;DialogResult=true;}),0,8));
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        Dialog("应用管理",470,body,Gap(buttons,22));
    }
}

sealed class RuntimeDetails:PanelWindow {
    internal RuntimeDetails(Session session){
        var d=session.Device;
        var body=Stack(Text("系统与恢复",23,Ink,true),
            Gap(Box(Stack(Text(session.Disk==""?"尚未配置":session.IsOS?"VioDroid OS 1.0 R4":"需要升级系统",18,Ink,true),
            Gap(Text("Violet 接口 v1   ·   本地用户会话",13,Purple),7),
            Gap(Text(d==null?"启动后检测 Android 架构和转译能力":"SDK "+d.Sdk+"   ·   "+string.Join(" / ",d.Abis),14,Muted),12),
            Gap(Text(d==null?"":d.NativeBridge?"系统声明的转译库  "+d.BridgeName:"未检测到 ARM 转译库",13,Muted),7),
            Gap(Text(d==null?"":d.Graphics,12,Muted),6))),16),
            Gap(Text("升级回退",16,Ink,true),20),
            Gap(Text(session.CanRollback?"可恢复上版镜像及配置。应用数据盘保持现状。":session.Birth!=""?"请先停止运行环境，再查看可用备份。":"当前没有可用的升级备份。",14,Muted),8));
        var undo=Button("恢复上一版",()=>DialogResult=true);undo.IsEnabled=session.CanRollback;
        var row=Row(undo,Gap(Button("完成",()=>DialogResult=false,true),0,10));row.HorizontalAlignment=HorizontalAlignment.Right;
        Dialog("系统与恢复",490,body,Gap(row,20));
    }
}
