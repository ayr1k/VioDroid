using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

sealed partial class Session {
    // A VD10 slot exists before WindowManager necessarily publishes the display.
    // Bound the wait: some guests only create DisplayContent on the first launch.
    void AwaitDisplay(int display){
        for(int i=0;i<3;i++){
            var text=Exec("dumpsys window displays | grep -E 'Display: mDisplayId=|DisplayContent\\{' | head -64");
            if(Regex.IsMatch(text,@"\b(?:mDisplayId|displayId)="+display+@"\b"))return;
            if(i<2)Thread.Sleep(100);
        }
    }

    internal string PlacementReason(string reason,int display){
        try{
            string text=Exec("pm has-feature android.software.activities_on_secondary_displays; dumpsys window displays | grep -E 'Display: mDisplayId=|DisplayContent\\{' | head -64");
            string feature=text.Split('\n')[0].Trim();
            if(feature=="false")return reason+"。Android 未声明副屏应用支持";
            if(feature=="true"&&Regex.IsMatch(text,@"\b(?:mDisplayId|displayId)=0\b")&&
                !Regex.IsMatch(text,@"\b(?:mDisplayId|displayId)="+display+@"\b"))return reason+"。Android 未列出目标屏";
        }catch(IOException){}
        return reason;
    }

    // Move only a single standard root task on display 0. Never reposition
    // the home screen, a shared stack, another user or another VD10 window.
    internal static int MovableTask(string dump,string package){
        if(!AppEntry.Valid(package))return -1;
        var map=ParseTasks(dump,true);
        string foreground;
        if(!map.TryGetValue(0,out foreground)||foreground!=package)return -1;
        bool primary=false,found=false;
        int id=-1;
        foreach(string raw in dump.Split('\n')){
            string line=raw.Trim();
            var header=Regex.Match(line,@"^Display #?(\d+)\b");
            if(header.Success){
                if(primary)break;
                primary=header.Groups[1].Value=="0";continue;
            }
            if(!primary)continue;
            var task=Regex.Match(line,@"^\*?\s*(?:Root)?Task\{[^}]*?#(\d+)\b");
            if(task.Success){
                if(id>0){
                    if(!found)return -1;
                    break;
                }
                if(!Regex.IsMatch(line,@"\btype=standard\b")||!Regex.IsMatch(line,@"\bU=0\b")||
                    !Regex.IsMatch(line,@"\bvisible=true\b")||!Regex.IsMatch(line,@"\bA=(?:\d+:)?"+Regex.Escape(package)+@"(?=\s|\})")||
                    !int.TryParse(task.Groups[1].Value,out id)||id<=0)return -1;
            }
            if(id<=0||!Regex.IsMatch(line,@"^\*?\s*Hist\s+#"))continue;
            if(!Regex.IsMatch(line,@"\bu0\s+"+Regex.Escape(package)+@"/\S+\s+t"+id+@"\b"))return -1;
            found=true;
        }
        return found?id:-1;
    }

    bool RequestPlacement(string package,int display,string activities){
        if(display<=0)return false;
        int task=MovableTask(activities,package);
        if(task<=0)return false;
        var result=call("guest_exec",new{name,command="am display move-stack "+task+" "+display,if_disk_id=Disk,if_birth=Birth});
        return StartProblem(result.S("stdout")+"\n"+result.S("stderr"),result.S("code"))==null;
    }

    // A splash screen can be on the correct display before the real app
    // restores an existing task on the primary. Bound recovery to startup.
    internal bool RecoverPlacement(string package,int display){
        if(!RequestPlacement(package,display,ReadActivityText()))return false;
        var expected=new Dictionary<int,string>{{display,package}};
        for(int i=0;i<3;i++){
            Thread.Sleep(150);
            if(WatchDisplays(expected)[display]==ScreenState.Owned)return true;
        }
        return false;
    }
}
