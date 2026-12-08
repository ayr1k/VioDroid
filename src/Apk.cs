using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Collections.Generic;

// Only extract literal manifest metadata. Android's package manager owns signature
// verification and update eligibility. Never extract archives to a host directory.
sealed class Apk:IDisposable {
    public string Package,Version,Title,Architectures,PathName,Digest,Disk;
    public string[] Abis=new string[0];
    public long Bytes;
    public List<string> Permissions=new List<string>();
    public static Apk Stage(string source,string disk){
        if(!AppEntry.Disk(disk)||!string.Equals(Path.GetExtension(source),".apk",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择单个 .apk 文件。");
        var inbox=Path.Combine(Bridge.Home,"inbox");Directory.CreateDirectory(inbox);
        var apk=new Apk{Disk=disk,PathName=Path.Combine(inbox,"vd-"+Guid.NewGuid().ToString("N")+".apk")};
        try{
            using(var input=File.OpenRead(source)){
                apk.Bytes=input.Length;
                if(input.Length<32||input.Length>512L*1024*1024)throw new InvalidDataException("仅支持不超过 512 MiB 的 APK。");
                using(var dst=new FileStream(apk.PathName,FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(dst);
            }
            using(var data=File.OpenRead(apk.PathName)){
                apk.Digest=Bridge.Hash(data);data.Position=0;
                using(var z=new ZipArchive(data,ZipArchiveMode.Read)){
                    var files=z.Entries.Where(e=>e.FullName=="AndroidManifest.xml").ToList();
                    if(files.Count!=1||files[0].Length<8||files[0].Length>4194304)throw new InvalidDataException("缺少有效的 Android 清单。");
                    var abis=z.Entries.Select(e=>e.FullName.Split('/')).Where(a=>a.Length==3&&a[0]=="lib"&&a[2].EndsWith(".so")).Select(a=>a[1]).Distinct().Take(8).ToArray();
                    apk.Abis=abis;
                    apk.Architectures=abis.Length==0?"未发现原生库":string.Join(" · ",abis.Select(a=>new string(a.Where(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-').Take(24).ToArray())));
                    using(var s=files[0].Open())using(var reader=new BinaryReader(s)){
                        byte[] manifest=reader.ReadBytes((int)files[0].Length);
                        if(manifest.Length!=files[0].Length||s.ReadByte()!=-1)throw new InvalidDataException("清单长度不符。");
                        new AndroidXml(manifest).Read(apk);
                    }
                }
            }
            if(!AppEntry.Valid(apk.Package))throw new InvalidDataException("不能识别应用包名。");
            if(string.IsNullOrWhiteSpace(apk.Title))apk.Title=apk.Package;
            return apk;
        }catch{apk.Dispose();throw;}
    }
    public void Dispose(){if(PathName!=null&&File.Exists(PathName))File.Delete(PathName);PathName=null;}

    // Android binary XML. All offsets are checked inside the containing chunk.
    sealed class AndroidXml {
        readonly byte[] b;
        int pool,strings,end,count,remaining=4194304;bool utf8;
        readonly Dictionary<int,string> known=new Dictionary<int,string>();
        internal AndroidXml(byte[] data){b=data;}
        static void Need(bool ok){if(!ok)throw new InvalidDataException("无法读取 Android 二进制清单。");}
        int U16(int i){Need(i>=0&&i<=b.Length-2);return BitConverter.ToUInt16(b,i);}
        int I32(int i){Need(i>=0&&i<=b.Length-4);return BitConverter.ToInt32(b,i);}
        int Length8(ref int p){Need(p<end);int n=b[p++];if(n<128)return n;Need(p<end);return ((n&127)<<8)+b[p++];}
        string Text(int index){
            Need(index>=0&&index<count);
            string result;if(known.TryGetValue(index,out result))return result;
            int off=I32(pool+index*4);Need(off>=0&&off<end-strings);
            int p=strings+off;
            if(utf8){
                Length8(ref p);int n=Length8(ref p);
                Need(n<=8192&&p+n<end&&b[p+n]==0);
                result=new UTF8Encoding(false,true).GetString(b,p,n);
            }else{
                Need(p+2<=end);int n=U16(p);p+=2;
                Need(n<=8192&&p+n*2+2<=end&&U16(p+n*2)==0);
                result=Encoding.Unicode.GetString(b,p,n*2);
            }
            remaining-=result.Length;Need(remaining>=0);
            known.Add(index,result);return result;
        }
        internal void Read(Apk apk){
            Need(U16(0)==3&&U16(2)==8&&I32(4)==b.Length);
            int pos=8,depth=0,attributes=0;bool root=false;
            while(pos<b.Length){
                int type=U16(pos),h=U16(pos+2),len=I32(pos+4);
                Need(h>=8&&len>=h&&len<=b.Length-pos);
                if(type==1){
                    Need(h>=28&&pool==0);
                    count=I32(pos+8);utf8=(I32(pos+16)&256)!=0;
                    int off=I32(pos+20);
                    Need(count>0&&count<=131072&&off>=h+4*count&&off<len);
                    pool=pos+h;strings=pos+off;end=pos+len;
                }else if(type==0x102){
                    Need(h>=16&&h+20<=len&&depth<256);
                    int e=pos+h;string tag=Text(I32(e+4));
                    if(depth==0){Need(!root&&tag=="manifest");root=true;}
                    int start=U16(e+8),stride=U16(e+10),n=U16(e+12);
                    Need(stride>=20&&start>=20&&h+start+(long)stride*n<=len);
                    attributes+=n;Need(attributes<=65536);
                    for(int j=0;j<n;j++){
                        int a=e+start+j*stride;
                        string k=Text(I32(a+4));
                        if(b[a+15]!=3)continue;
                        string v=Text(I32(a+16));
                        if(depth==0&&k=="package"&&I32(a)==-1){Need(apk.Package==null);apk.Package=v;}
                        if(depth==0&&k=="split"&&v!="")throw new InvalidDataException("这是拆分 APK。请选择完整的单文件 APK。");
                        if(depth==0&&k=="versionName")apk.Version=Safe(v);
                        if(depth==1&&tag=="application"&&k=="label")apk.Title=Safe(v);
                        if(depth==1&&tag.StartsWith("uses-permission",StringComparison.Ordinal)&&k=="name"&&apk.Permissions.Count<128)apk.Permissions.Add(Safe(v));
                    }
                    depth++;
                }else if(type==0x103){Need(depth>0);depth--;}
                pos+=len;
            }
            Need(root&&depth==0);
        }
        static string Safe(string s){return new string(s.Where(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(120).ToArray());}
    }
}
