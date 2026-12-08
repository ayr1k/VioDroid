using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Linq;

// Build a QEMU direct-boot image with a new kernel ramdisk, not a host-side
// launcher profile. Only one known base layout is accepted. Keep system.efs intact.
static class SystemImage {
    internal const string Release="VioDroid OS 1.0 R5";
    internal const string BaseHash="735cb962ec6bd92b62eb82a812831a38d79a0dfdf12b7973d2d0f7ab001ba68e";
    internal const long BaseSize=2342518784L;
    internal const string ImageHash="35290a7c2023a242325e78a24381d8179d30e75e468d73284920c5e1583841a8";
    internal const string R4Hash="216043939d9f52d8219f8397ccb6b686fdaece12d674a4f9793ae28e50261c09";
    internal const string R3Hash="ab1b7a3f48543633296d623f547f28661fe3a7b72266f92b79527f632e7903f6";
    internal const string R2Hash="a4fa0f82bc0296e35dfdf5843eeb85a7cd2edacb18088cd6c5b1eb8cd6754d89";
    internal const string InitialHash="dda19d8afe7e99f3583d1af579d193961e2246dd5d3261c5eb04a7705df631ba";
    internal const string LegacyHash="5504637796f0c295d0be71ee2b14f4737bd7751124bf4b977992ccb4008b0bd7";
    internal const long ImageSize=2351034368L;
    internal static string Hash(Stream input){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
    }
    const int Sector=2048,OriginalRamdisk=8492807;
    static byte[] Asset(string key){
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(key))
        using(var ms=new MemoryStream()){input.CopyTo(ms);return ms.ToArray();}
    }
    static void Require(bool value){if(!value)throw new InvalidDataException("基础镜像校验失败。请选择 Violet 镜像中心的 Bliss OS 16.9.7 FOSS 原版。");}
    static byte[] Read(Stream stream,long at,int count){
        stream.Position=at;byte[] data=new byte[count];int n=0;
        while(n<count){int read=stream.Read(data,n,count-n);if(read==0)throw new EndOfStreamException();n+=read;}return data;
    }
    static void Align(Stream f,int n){while(f.Position%n!=0)f.WriteByte(0);}
    static void Add(Stream output,int inode,string name,byte[] body){
        var h=new StringBuilder("070701");
        foreach(int field in new[]{inode,33261,0,0,1,0,body.Length,0,0,0,0,name.Length+1,0})h.Append(field.ToString("x8"));
        byte[] bytes=Encoding.ASCII.GetBytes(h.ToString()+name+"\0");output.Write(bytes,0,bytes.Length);
        Align(output,4);output.Write(body,0,body.Length);Align(output,4);
    }
    static byte[] Overlay(byte[] original){
        using(var raw=new MemoryStream(original)){
            Require(Hash(raw)=="f350030b9056d550daa9ea3a96ab0d91c7115c1052699fdfe0a500f0fc27ba23");
            raw.Position=0;
            using(var zip=new GZipStream(raw,CompressionMode.Decompress))
            using(var unpacked=new MemoryStream()){
                zip.CopyTo(unpacked);
                // Offset and length of /init are bound to the verified original archive.
                string init=Encoding.UTF8.GetString(Read(unpacked,2001268,12336));
                Require(init.StartsWith("#!/bin/busybox sh")&&init.Contains("\nmount_data\nmount_sdcard\n"));
                init=init.Replace("\nmount_data\nmount_sdcard\n","\nmount_data\n. /viodroid-boot.sh\nmount_sdcard\n");
                using(var result=new MemoryStream()){
                    result.Write(original,0,original.Length);Align(result,4);
                    Add(result,801,"init",Encoding.UTF8.GetBytes(init));
                    Add(result,802,"viodroid-boot.sh",Asset("VioBoot"));
                    Add(result,803,"viodroid.dex",Asset("VioDisplay"));
                    Add(result,804,"TRAILER!!!",new byte[0]);Align(result,4);
                    return result.ToArray();
                }
            }
        }
    }
    static void Both(Stream output,long at,int n){
        byte[] bytes=BitConverter.GetBytes(n);output.Position=at;output.Write(bytes,0,4);
        Array.Reverse(bytes);output.Write(bytes,0,4);
    }
    internal static void Build(Stream source,Stream dest){
        Require(source.Length==ImageSize||source.Length==BaseSize||source.Length==2351032320L||source.Length==2351034368L);
        string digest=Hash(source);
        bool legacy=digest==LegacyHash||digest==InitialHash||digest==R2Hash||digest==R3Hash||digest==R4Hash;
        if(digest==ImageHash){
            source.Position=0;source.CopyTo(dest,1024*1024);return;
        }
        Require(legacy||digest==BaseHash);
        int[] records={41514,82114};
        foreach(int record in records){
            byte[] header=Read(source,record,33);
            Require(legacy||(BitConverter.ToInt32(header,2)==0x36a8&&BitConverter.ToInt32(header,10)==OriginalRamdisk));
        }
        byte[] image=Overlay(Read(source,0x36a8*Sector,OriginalRamdisk));
        source.Position=0;source.CopyTo(dest,1024*1024);
        // Both older boot records and volume sizes below are replaced. Only
        // truncate the newly created staging stream, never the source ISO.
        if(legacy){dest.SetLength(BaseSize);dest.Position=BaseSize;}
        Align(dest,Sector);
        int lba=checked((int)(dest.Position/Sector));
        dest.Write(image,0,image.Length);Align(dest,Sector);
        int size=checked((int)(dest.Length/Sector));
        foreach(int record in records){Both(dest,record+2,lba);Both(dest,record+10,image.Length);}
        foreach(int block in new[]{16,18})Both(dest,block*Sector+80,size);
        dest.Position=dest.Length;
    }
    internal static string DisplayHash {
        get{using(var data=new MemoryStream(Asset("VioDisplay")))return Hash(data);}
    }
    internal static string Fingerprint {
        get{using(var data=new MemoryStream(Asset("VioBoot").Concat(Asset("VioDisplay")).ToArray()))return Hash(data);}
    }
    internal static void Publish(string source,string target,bool createOnly=false){
        bool migrate=Path.GetFullPath(source).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase);
        string temp=target+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using(var input=File.OpenRead(source))
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                Build(input,output);output.Flush(true);
            }
            using(var output=File.OpenRead(temp))Require(output.Length==ImageSize&&Hash(output)==ImageHash);
            if(!createOnly&&File.Exists(target))File.Replace(temp,target,migrate&&!File.Exists(target+".original")?target+".original":null);else File.Move(temp,target);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
