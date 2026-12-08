using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// A missing resumed activity is common during activity handoffs. Keep it
// separate from a positive observation of another app on the display.
enum ScreenState { Owned, Unknown, Other, Primary, Elsewhere, NoProcess, Unavailable, Background, Conflict }

sealed partial class Session {
    internal static string ScreenNote(ScreenState state){
        switch(state){
            case ScreenState.Primary:return "应用已在 Android 主屏打开";
            case ScreenState.Elsewhere:return "应用正在另一块屏幕上显示";
            case ScreenState.Other:return "另一个应用占用了独立窗口";
            case ScreenState.Background:return "应用进程仍在，Android 未报告可见窗口";
            case ScreenState.Conflict:return "这块屏幕上的窗口归属不一致，已暂停显示";
            case ScreenState.NoProcess:return "未检测到应用主进程，应用可能已退出";
            case ScreenState.Unavailable:return "暂时无法读取 Android 窗口状态";
            default:return "暂时无法确认应用所在的窗口";
        }
    }

    // Only accept a real, visible window on this screen, never a task from
    // Recents, a hidden surface, the primary screen or a package in its title.
    internal static Dictionary<int,string> VisibleOwners(string text){
        var owners=new Dictionary<int,string>();
        foreach(string block in Regex.Split(text,@"(?m)^\s*Window #\d+\s+Window\{").Skip(1)){
            var display=Regex.Match(block,@"(?m)^[ \t]*mDisplayId=(\d+)\b");
            var package=Regex.Match(block,@"(?m)^[ \t]*mOwnerUid=\d+[^\r\n]*?\bpackage=([a-zA-Z0-9_.]+)\b");
            int id;
            if(!int.TryParse(display.Groups[1].Value,out id)||id<=0||
                !Regex.IsMatch(block,@"\bisVisible=true\b")||
                Regex.IsMatch(block,@"\b(?:mHasSurface|isOnScreen)=false\b"))continue;
            string name=package.Groups[1].Value;
            if(!AppEntry.Valid(name)||!Regex.IsMatch(block,@"^[^\r\n]*\bu0\b"))name="";
            string prev;
            owners[id]=owners.TryGetValue(id,out prev)&&prev!=name?"":name;
        }
        return owners;
    }
    internal static ScreenState Locate(int display,string package,Dictionary<int,string> tasks,
        Dictionary<int,string> focus,Dictionary<int,string> visible,string activities){
        if(display<=0||!AppEntry.Valid(package))return ScreenState.Unknown;
        string top,front,owner;
        tasks.TryGetValue(display,out top);focus.TryGetValue(display,out front);
        visible.TryGetValue(display,out owner);
        if(top==package&&(front==null||front==package))return ScreenState.Owned;
        string current=front??top;
        if(current!=null&&current!=package&&SystemPageOver(activities,display,package,current))
            return ScreenState.Owned;
        // A focused app can stay visible without being resumed in a multi-window guest.
        if(front==package&&(owner==package||(top==null&&owner==null)))return ScreenState.Owned;
        if(top==null&&front==null&&owner==package)return ScreenState.Owned;
        if(owner=="")return ScreenState.Conflict;
        if(tasks.Any(p=>p.Key==0&&p.Value==package)||focus.Any(p=>p.Key==0&&p.Value==package))return ScreenState.Primary;
        if(tasks.Any(p=>p.Key!=display&&p.Value==package)||focus.Any(p=>p.Key!=display&&p.Value==package))return ScreenState.Elsewhere;
        return current!=null||!string.IsNullOrEmpty(owner)?ScreenState.Other:ScreenState.Unknown;
    }

    Dictionary<int,string> ReadVisibleOwners(){
        return VisibleOwners(Exec("dumpsys window windows | grep -E 'Window #[0-9]+ Window\\{|mDisplayId=|mOwnerUid=|isOnScreen=|isVisible=|mHasSurface=' | head -640"));
    }

    internal Dictionary<int,ScreenState> WatchDisplays(Dictionary<int,string> expected,Dictionary<int,string> notes=null){
        var results=new Dictionary<int,ScreenState>();
        if(expected.Count==0)return results;
        string activities=ReadActivityText();
        var tasks=ParseTasks(activities,true);
        var focus=new Dictionary<int,string>();
        var visible=new Dictionary<int,string>();
        var uncertain=expected.Where(p=>!tasks.ContainsKey(p.Key)||tasks[p.Key]!=p.Value).ToArray();
        if(uncertain.Length>0){
            focus=ReadWindowFocus();
            if(uncertain.Any(p=>!focus.ContainsKey(p.Key)||focus[p.Key]==p.Value))
                visible=ReadVisibleOwners();
        }
        TaskEvidence fallback=null;
        Dictionary<int,string> drawn=null;
        foreach(var p in expected){
            var state=Locate(p.Key,p.Value,tasks,focus,visible,activities);
            if(state==ScreenState.Unknown){
                if(fallback==null){
                    fallback=ReadTaskEvidence();
                    drawn=TaskEvidence.DrawnActivities(activities);
                }
                state=fallback.Resolve(p.Key,p.Value,drawn);
                if(notes!=null)notes[p.Key]=fallback.Summary(p.Key,p.Value,drawn);
            }
            results[p.Key]=state;
        }
        return results;
    }

    internal ScreenState Diagnose(string package,ScreenState state){
        if(!AppEntry.Valid(package)||(state!=ScreenState.Unknown&&state!=ScreenState.Other))return state;
        try{
            string answer=Exec("if command -v pidof >/dev/null; then if pidof "+package+" >/dev/null; then echo running; else echo missing; fi; fi; true");
            if(answer.Trim()=="missing")return ScreenState.NoProcess;
            if(answer.Trim()=="running"&&state==ScreenState.Unknown)return ScreenState.Background;
        }catch(IOException){}
        return state;
    }
}
