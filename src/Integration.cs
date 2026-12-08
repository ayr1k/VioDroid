using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;

sealed class Features {
    public bool Gpu {get;set;}
    public bool Audio {get;set;}
    public bool Notify {get;set;}
    public bool Clipboard {get;set;}
    public bool Drop {get;set;}
    public int Idle {get;set;}
    public Features(){Audio=true;}
}

sealed partial class Session {
    internal void Pause(bool pause){
        if(Birth=="")throw new IOException("运行环境已停止。");
        if(Paused==pause)return;
        call(pause?"instance_pause":"instance_resume",new{name,if_birth=Birth});
        Paused=pause;
    }
    string Exec(string command){
        var r=call("guest_exec",new{name,command,if_disk_id=Disk,if_birth=Birth});
        if(r.S("code")!="0")throw new IOException("Android 未能完成操作。"+r.S("stdout").Trim().Substring(0,Math.Min(240,r.S("stdout").Trim().Length)));
        return r.S("stdout");
    }
    internal void Prepare(string package,string disk){
        if(!AppEntry.Valid(package)||!AppEntry.Disk(disk)||disk!=Disk)throw new IOException("快捷方式已失效。");
        Ensure(disk);
        if(!Apps.Any(a=>a.Package==package&&a.Launchable))Catalog();
        if(!Apps.Any(a=>a.Package==package&&a.Launchable))throw new IOException("应用没有启动入口，请尝试重新安装。");
    }
    internal void Trim(){
        // Trim only installed applications. Never issue force-stop for idle work.
        var names=Apps.Select(a=>a.Package).Where(AppEntry.Valid).Take(24).ToList();
        if(names.Count>0)Exec("for p in "+string.Join(" ",names)+"; do am send-trim-memory \"$p\" RUNNING_LOW >/dev/null 2>&1 || true; done");
    }
    internal bool MediaPlaying(){
        return Exec("dumpsys audio | grep -iE 'state[:= ]+started|state[:= ]+playing' | head -1; dumpsys media_session | grep 'state=3' | head -1; true").Trim()!="";
    }
    internal HashSet<string> Notifications(){
        var apps=new HashSet<string>(Apps.Select(a=>a.Package));
        var result=new HashSet<string>();
        foreach(string row in Exec("cmd notification list | head -128").Split('\n')){
            var f=row.Trim().Split('|');
            if(f.Length>=3&&apps.Contains(f[1]))result.Add(f[1]+"|"+f[2]);
        }
        return result;
    }
    internal void SendText(string value){
        if(!Options.Clipboard)throw new IOException("请在环境设置中启用文本互通。");
        WriteClipboard(value);
    }
    internal void PastePrimary(){Exec("input -d 0 keyevent 279");}
    internal void WriteClipboard(string value){
        if(string.IsNullOrEmpty(value)||value.Contains('\0')||Encoding.UTF8.GetByteCount(value)>3072)throw new IOException("一次最多发送 3072 字节非空文本。");
        var r=call("android_clipboard_set",new{name,text=value,if_disk_id=Disk});
        if(r.S("written")!="True")throw new IOException("Android 没有确认写入。");
    }
    internal string ReceiveText(){
        if(!Options.Clipboard)throw new IOException("未启用文本互通。");
        return call("android_clipboard_get",new{name,if_disk_id=Disk}).S("text");
    }
    internal string Push(string path){
        if(!Options.Drop)throw new IOException("未启用文件拖放。");
        string leaf=Path.GetFileName(path);
        if(string.IsNullOrWhiteSpace(leaf)||!File.Exists(path)||leaf.StartsWith(".")||leaf.Length>150)throw new IOException("请选择普通文件。");
        string file="drop-"+Guid.NewGuid().ToString("N")+".bin",temp=Path.Combine(Bridge.Home,"inbox",file);
        try{
            string hash;
            using(var input=File.OpenRead(path)){
                if(input.Length<1||input.Length>536870912)throw new IOException("文件大小须介于 1 字节与 512 MiB 之间。");
                hash=Bridge.Hash(input);input.Position=0;
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(stream);
            }
            var reply=call("guest_push",new{name,file,filename=leaf,if_disk_id=Disk});
            if(reply.S("sha256")!=hash)throw new IOException("传输摘要不匹配。");
            return reply.S("guest_path");
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
