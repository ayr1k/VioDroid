using System;
using System.IO;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed partial class Session {
    internal string Pending {get{return Path.Combine(Bridge.Root,"upgrade-pending.json");}}
    internal string Rollback {get{return Path.Combine(Bridge.Root,"upgrade-previous.json");}}
    internal bool CanRollback {get{return Disk!=""&&IsOS&&Birth==""&&File.Exists(Rollback);}}
    internal static string FileHash(string path){using(var input=File.OpenRead(path))return Bridge.Hash(input);}
    string PreviousPath(string digest){
        if(digest==SystemImage.R4Hash)return SavedIso+".v10r4";
        if(digest==SystemImage.R3Hash)return SavedIso+".v10r3";
        if(digest==SystemImage.R2Hash)return SavedIso+".v10r2";
        if(digest==SystemImage.InitialHash)return SavedIso+".v10";
        if(digest==SystemImage.LegacyHash)return SavedIso+".v05";
        if(digest==SystemImage.BaseHash)return SavedIso+".original";
        return null;
    }
    void SetOptions(bool nat,bool gpu,bool audio){
        call("instance_settings",new{name,cpu=2,memory_mib=3072,graphics=gpu?"virgl":"software",
            network=nat?"nat":"offline",audio=audio?"dsound":"off",if_disk_id=Disk});
        Refresh();
    }
    Map ReadUpdate(string path){
        var m=Bridge.Json.Deserialize<Map>(File.ReadAllText(path));
        if(!AppEntry.Disk(Disk)||m.S("disk")!=Disk||m.S("mounted")!=mounted||m.Obj("config")==null)
            throw new IOException("升级记录与当前数据盘不匹配，未更改环境。");
        return m;
    }
    void BeginUpdate(bool changing){
        string hash=changing&&File.Exists(SavedIso)?FileHash(SavedIso):"";
        if(hash!=""&&hash!=SystemImage.ImageHash&&PreviousPath(hash)==null)
            throw new IOException("当前系统镜像的校验失败。请备份并移走损坏的镜像，再重新导入。");
        var config=File.Exists(Config)?Bridge.Json.Deserialize<Map>(File.ReadAllText(Config)):new Map();
        Bridge.Save(Pending,new{disk=Disk,mounted,hash,config,nat=Online,gpu=Gpu,audio=Audio});
    }
    internal void UndoUpgrade(){
        Refresh();
        if(!CanRollback||File.Exists(Pending))throw new IOException("当前无法回退。");
        var m=ReadUpdate(Rollback);
        var backup=PreviousPath(m.S("hash"));
        if(backup==null||!File.Exists(backup)||FileHash(backup)!=m.S("hash"))
            throw new IOException("上一版镜像校验失败，未更改环境。");
        File.Move(Rollback,Pending);
        Recover();
    }
    internal void Recover(){
        Refresh();
        if(Birth!="")throw new IOException("请停止 Android 后再恢复升级。");
        var m=ReadUpdate(Pending);
        string hash=m.S("hash"),previous=PreviousPath(hash);
        if(previous!=null){
            if(!File.Exists(SavedIso)||FileHash(SavedIso)!=hash){
                if(!File.Exists(previous)||FileHash(previous)!=hash)
                    throw new IOException("恢复镜像的摘要不匹配，操作已中止。");
                if(File.Exists(SavedIso))File.Replace(previous,SavedIso,null);
                else File.Move(previous,SavedIso);
            }
        }
        Bridge.Save(Config,m.Obj("config"));ReadConfig();
        SetOptions(m.S("nat")=="True",m.S("gpu")=="True",m.S("audio")=="True");
        File.Delete(Pending);
    }
}
