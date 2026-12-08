using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// This fallback is used only when neither the resumed activity nor the focused
// window identifies a foreground app. Never infer ownership from pidof alone.
sealed class TaskEvidence {
    internal readonly Dictionary<int,string> Owners=new Dictionary<int,string>();
    internal readonly HashSet<int> Displays=new HashSet<int>();
    internal readonly HashSet<int> Hidden=new HashSet<int>();
    internal bool Available;

    void Add(int id,string name){
        string prior;
        if(Owners.TryGetValue(id,out prior)&&prior!=name)name="";
        Owners[id]=name;
    }
    internal static TaskEvidence Parse(string text){
        var result=new TaskEvidence();
        int display=-1;bool user=false;
        foreach(string raw in text.Split('\n')){
            string line=raw.Trim();
            if(line.StartsWith("RootTask ",StringComparison.Ordinal)||line.StartsWith("Stack ",StringComparison.Ordinal)){
                display=-1;user=false;
                var header=Regex.Match(line,@"^(?:RootTask|Stack) id=\d+\b.*?\bdisplayId=(\d+)\b");
                int id;
                if(!header.Success||!int.TryParse(header.Groups[1].Value,out id))continue;
                display=id;user=Regex.IsMatch(line,@"\buserId=0\b");
                result.Displays.Add(display);result.Available=true;
                continue;
            }
            if(display<0||!Regex.IsMatch(line,@"^taskId=\d+:"))continue;
            if(Regex.IsMatch(line,@"\bvisible=false\b")){result.Hidden.Add(display);continue;}
            if(!Regex.IsMatch(line,@"\bvisible=true\b"))continue;
            // taskId's base component may still name the previous app. Use only
            // the actual topActivity, and require the guest's primary user.
            var top=Regex.Match(line,@"\btopActivity=(?:ComponentInfo\{)?([a-zA-Z0-9_.]+)/[^\s}]+\}?\s*$");
            string name=top.Groups[1].Value;
            if(!user||!Regex.IsMatch(line,@"\buserId=0\b")||!AppEntry.Valid(name))name="";
            result.Add(display,name);
        }
        return result;
    }

    // Pair activity visibility with the immediately preceding history record.
    // A task name, an old history entry or a visibility request alone is not enough.
    internal static Dictionary<int,string> DrawnActivities(string text){
        var result=new TaskEvidence();
        int display=-1;string name=null;
        foreach(string raw in text.Split('\n')){
            string line=raw.Trim();
            if(line.StartsWith("Display ",StringComparison.Ordinal)){
                name=null;
                var head=Regex.Match(line,@"^Display #?(\d+)\b");
                if(!int.TryParse(head.Groups[1].Value,out display))display=-1;
                continue;
            }
            if(display<0)continue;
            if(Regex.IsMatch(line,@"^\*?\s*(?:Root)?Task\{")){name=null;continue;}
            if(Regex.IsMatch(line,@"^\*?\s*Hist\s+#")){
                var item=Regex.Match(line,@"^\*?\s*Hist\s+#\d+:\s*ActivityRecord\{[^}]*?\bu0\s+([\w.]+)/");
                name=AppEntry.Valid(item.Groups[1].Value)?item.Groups[1].Value:"";
                continue;
            }
            if(name==null||!line.StartsWith("mVisibleRequested=",StringComparison.Ordinal))continue;
            if(Regex.IsMatch(line,@"\bmVisible=true\b")&&Regex.IsMatch(line,@"\bmClientVisible=true\b")&&
                Regex.IsMatch(line,@"\breportedVisible=true\b")&&Regex.IsMatch(line,@"^mVisibleRequested=true\b"))
                result.Add(display,name);
            name=null;
        }
        return result.Owners;
    }
    internal ScreenState Resolve(int id,string package,Dictionary<int,string> drawn){
        string task,activity;
        Owners.TryGetValue(id,out task);drawn.TryGetValue(id,out activity);
        // The root-task snapshot is taken after the activity snapshot. Do not
        // authorize a stale drawn activity if the display now has only hidden tasks.
        if(task==null&&activity!=null&&Hidden.Contains(id))return ScreenState.Conflict;
        if(task==""||activity==""||(task!=null&&activity!=null&&task!=activity))return ScreenState.Conflict;
        if(task!=null||activity!=null)return (task??activity)==package?ScreenState.Owned:ScreenState.Other;
        if(Owners.Any(p=>p.Key==0&&p.Value==package)||drawn.Any(p=>p.Key==0&&p.Value==package))return ScreenState.Primary;
        if(Owners.Any(p=>p.Key!=id&&p.Value==package)||drawn.Any(p=>p.Key!=id&&p.Value==package))return ScreenState.Elsewhere;
        return ScreenState.Unknown;
    }
    internal string Summary(int id,string package,Dictionary<int,string> drawn){
        string task,activity;
        Owners.TryGetValue(id,out task);drawn.TryGetValue(id,out activity);
        string stack=task!=null?MatchName(task,package):!Available?"未读到":Hidden.Contains(id)?"仅后台":Displays.Contains(id)?"无前台":"未列出此屏";
        return "可见任务 "+stack+" · 已显示活动 "+MatchName(activity,package);
    }
    static string MatchName(string name,string package){
        return name==null?"无":name==""?"不明确":name==package?"本应用":"其他应用";
    }
}

sealed partial class Session {
    TaskEvidence ReadTaskEvidence(){
        try{
            return TaskEvidence.Parse(Exec("am stack list | grep -E '^[[:space:]]*((RootTask|Stack) id=|taskId=)' | head -256"));
        }catch(IOException){return new TaskEvidence();}
    }
}
