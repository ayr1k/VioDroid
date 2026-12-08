using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

// Android command output is only a hint. Only the foreground task of this
// exact display can make a dedicated window visible.
sealed class DisplayLaunchException:IOException {
    internal DisplayLaunchException(string message):base(message){}
}

sealed partial class Session {
    const string Launcher=" -a android.intent.action.MAIN -c android.intent.category.LAUNCHER";
    internal static string LauncherComponent(string package,string text){
        if(!AppEntry.Valid(package))return null;
        foreach(string raw in text.Split('\n')){
            string c=raw.Trim();
            if(c.Length<=512&&c.StartsWith(package+"/",StringComparison.Ordinal)&&
                Regex.IsMatch(c.Substring(package.Length+1),@"\A\.?[a-zA-Z_$][a-zA-Z0-9_$]*(?:\.[a-zA-Z_$][a-zA-Z0-9_$]*)*\z"))
                return c;
        }
        return null;
    }
    string ResolveLauncher(string package){
        var cmd="cmd package resolve-activity --brief --user 0"+Launcher+" -p "+package;
        var result=call("guest_exec",new{name,command=cmd,if_disk_id=Disk,if_birth=Birth});
        return result.S("code")=="0"?LauncherComponent(package,result.S("stdout")):null;
    }
    const string NoEntry="Android 找不到应用启动入口";
    const string NoDisplay="Android 尚未识别目标显示屏";
    internal static string StartProblem(string text,string code){
        if(Regex.IsMatch(text,@"(?i)permission denial|securityexception|not allowed to launch|permission denied"))
            return "Android 拒绝了此启动请求";
        if(Regex.IsMatch(text,@"(?i)invalid display|\bdisplay\s*(?:#?\d+\s*)?(?:removed|not found|does not exist)"))
            return NoDisplay;
        if(Regex.IsMatch(text,@"(?i)unable to resolve|does not exist|no activity found|error type 3"))
            return NoEntry;
        if(Regex.IsMatch(text,@"(?i)not resizable|not resizeable|does not support multi"))
            return "Android 报告应用不支持此窗口模式";
        if(Regex.IsMatch(text,@"(?i)status:\s*timeout"))return "Android 启动等待超时";
        if(code!="0"||Regex.IsMatch(text,@"(?im)^\s*(?:error\b|exception\b|failure\b|[a-z0-9_.]+Exception:)")){
            var number=Regex.Match(text,@"(?i)error code\s*[:=]?\s*(-?\d{1,6})\b");
            return "Android 报告启动错误"+(number.Success?"（代码 "+number.Groups[1].Value+"）":"");
        }
        return null;
    }
    string DispatchLaunch(string package,int display){
        if(!AppEntry.Valid(package)||display<0)throw new InvalidDataException("窗口标识无效。");
        string component=ResolveLauncher(package);
        string basic="am start --user 0 --display "+display;
        string command=basic+(display>0?" --windowingMode 1":"")+Launcher+" -f 0x10200000";
        // The explicit, validated component can include '$' for nested classes.
        string target=component==null?" -p "+package:" -n '"+component+"'";
        var result=call("guest_exec",new{name,command=command+target,if_disk_id=Disk,if_birth=Birth});
        if(display>0&&Regex.IsMatch(result.S("stdout")+"\n"+result.S("stderr"),@"(?i)(unknown|unrecognized|invalid) option[^\n]*windowingMode")){
            command=basic+Launcher+" -f 0x10200000";
            result=call("guest_exec",new{name,command=command+target,if_disk_id=Disk,if_birth=Birth});
        }
        string failure=StartProblem(result.S("stdout")+"\n"+result.S("stderr"),result.S("code"));
        // WindowManager can register a VD10 display just after its ID is allocated.
        if(display>0&&failure==NoDisplay){
            Thread.Sleep(300);
            result=call("guest_exec",new{name,command=command+target,if_disk_id=Disk,if_birth=Birth});
            failure=StartProblem(result.S("stdout")+"\n"+result.S("stderr"),result.S("code"));
        }
        // Only retry an explicitly unresolved component, never an ambiguous launch.
        if(component!=null&&failure==NoEntry){
            result=call("guest_exec",new{name,command=command+" -p "+package,if_disk_id=Disk,if_birth=Birth});
            failure=StartProblem(result.S("stdout")+"\n"+result.S("stderr"),result.S("code"));
        }
        return failure;
    }
    // A permission sheet or system file picker may cover the requested activity.
    // Require the same display AND Android task, never a bare system package.
    internal static bool SystemPageOver(string text,int display,string package,string controller){
        if(!AppWindow.Allowed(controller,package)||controller==package)return false;
        bool inside=false;
        string task=null;
        foreach(var raw in text.Split('\n')){
            string line=raw.Trim();
            var head=Regex.Match(line,@"^Display #?(\d+)\b");
            if(head.Success){inside=head.Groups[1].Value==display.ToString();task=null;continue;}
            if(!inside)continue;
            var item=Regex.Match(line,@"^\*?\s*Hist\s+#\d+:\s*ActivityRecord\{[^}]*?\bu0\s+([\w.]+)/\S+\s+t(\d+)\b");
            if(!item.Success)continue;
            if(task==null){
                if(item.Groups[1].Value!=controller)return false;
                task=item.Groups[2].Value;
            }else return item.Groups[2].Value==task&&item.Groups[1].Value==package;
        }
        return false;
    }
    internal void StartOn(string package,int display){
        if(display<=0)throw new InvalidDataException("独立窗口必须使用独立显示屏。");
        if(!AppEntry.Valid(package))throw new InvalidDataException("应用包名无效。");
        AwaitDisplay(display);
        string failure=DispatchLaunch(package,display);
        var timer=Stopwatch.StartNew();
        bool elsewhere=false,placementTried=false,primary=false;
        int pass=0;
        do{
            string activities=ReadActivityText();
            var map=ParseTasks(activities,true);
            string top;
            if(map.TryGetValue(display,out top)&&top==package)return;
            if(top!=null&&SystemPageOver(activities,display,package,top))return;
            elsewhere=false;
            primary=map.ContainsKey(0)&&map[0]==package;
            if(primary&&pass>=1&&!placementTried&&failure==null&&(top==null||top=="com.android.launcher3"||top=="com.android.systemui")){
                placementTried=true;
                if(RequestPlacement(package,display,activities)){timer.Restart();continue;}
            }
            foreach(var pair in map)if(pair.Key!=display&&pair.Value==package)elsewhere=true;
            if(++pass>=2&&(failure!=null||top==null||AppWindow.Allowed(top,package)||pass%3==0)){
                var focused=ReadWindowFocus();
                string focus;
                focused.TryGetValue(display,out focus);
                if(focus==package&&top==null)return;
                if(pass>=3&&(focus==package||(focus==null&&top==null))){
                    var state=Locate(display,package,map,focused,ReadVisibleOwners(),activities);
                    if(state==ScreenState.Unknown&&pass%3==0)
                        state=ReadTaskEvidence().Resolve(display,package,TaskEvidence.DrawnActivities(activities));
                    if(state==ScreenState.Owned)return;
                    if(state==ScreenState.Primary)primary=true;
                    if(state==ScreenState.Primary||state==ScreenState.Elsewhere)elsewhere=true;
                }
                foreach(var pair in focused)if(pair.Key!=display&&pair.Value==package)elsewhere=true;
            }
            if((failure!=null&&pass>=3)||(elsewhere&&timer.ElapsedMilliseconds>=2500))break;
            Thread.Sleep(pass<5?120:280);
        }while(timer.ElapsedMilliseconds<6500);
        string reason=failure??(primary?"Android 将任务保留在主屏":elsewhere?"应用出现在其他显示屏上":"未在指定的显示屏上看到应用进入前台");
        throw new DisplayLaunchException(PlacementReason(reason,display)+"（屏幕 "+display+"）。");
    }
    internal void StartPrimary(string package){
        if(Gpu)throw new IOException("兼容窗口需要软件渲染。请先停止环境，在环境设置中关闭 VirGL。");
        string problem=DispatchLaunch(package,0);
        if(problem!=null)throw new IOException(problem+"（Android 主屏）。");
    }
    internal static Dictionary<int,string> ParseTasks(string output,bool includePrimary=false){
        var result=new Dictionary<int,string>();
        var scores=new Dictionary<int,int>();int id=-1;
        foreach(var raw in output.Split('\n')){
            string line=raw.Trim();
            var head=Regex.Match(line,@"^Display\s+#?(\d+)\b|^Display:\s*mDisplayId=(\d+)\b|^DisplayContent\{[^\r\n]*?\bdisplayId=(\d+)\b");
            if(head.Success){
                int next;
                id=int.TryParse(head.Groups[1].Value+head.Groups[2].Value+head.Groups[3].Value,out next)?next:-1;
                continue;
            }
            if(id<0||id==0&&!includePrimary)continue;
            int score=Regex.IsMatch(line,@"^(?:\*\s*)?(?:topResumedActivity|mResumedActivity|ResumedActivity)\s*[:=]")?3:
                Regex.IsMatch(line,@"^mCurrentFocus\s*=")?2:Regex.IsMatch(line,@"^mFocusedApp\s*=")?1:0;
            if(score==0||scores.ContainsKey(id)&&scores[id]>=score)continue;
            var hit=Regex.Match(line,@"(?:^|\s)([a-zA-Z][\w]*(?:\.[a-zA-Z][\w]*)+)/");
            if(hit.Success){result[id]=hit.Groups[1].Value;scores[id]=score;}
        }
        return result;
    }
    string ReadActivityText(){
        return Exec("dumpsys activity activities | grep -E '^[[:space:]]*Display #?[0-9]+|ResumedActivity|mFocusedApp[[:space:]]*=|Hist[[:space:]]+#|mVisibleRequested=.*mClientVisible=|[[:space:]]Task[{]|RootTask[{]' | head -480");
    }
    Dictionary<int,string> ReadWindowFocus(){
        return ParseTasks(Exec("dumpsys window displays | grep -E 'Display: mDisplayId=|DisplayContent\\{|mCurrentFocus=|mFocusedApp=' | head -120"),true);
    }
}
