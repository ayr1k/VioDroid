using System;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Sockets;

// One bounded request at a time over the private virtio-video socket. No TCP,
// adb, default-screen capture or shared pointer fallback.
sealed class DisplayBus:IDisposable {
    internal sealed class LocalPath:EndPoint {
        readonly string file;
        public LocalPath(string name){file=name;}
        public override AddressFamily AddressFamily {get{return AddressFamily.Unix;}}
        public override SocketAddress Serialize(){
            var b=Encoding.UTF8.GetBytes(file);
            if(b.Length>=108)throw new IOException("TEMP 路径过长，无法连接本地显示通道。");
            var address=new SocketAddress(AddressFamily.Unix,110);
            for(int i=0;i<b.Length;i++)address[i+2]=b[i];return address;
        }
        public override EndPoint Create(SocketAddress address){return this;}
    }
    // Negative VD10 replies at frame boundaries preserve packet alignment.
    internal sealed class CaptureError:IOException {
        internal CaptureError(string reason):base(reason){}
    }
    internal sealed class Slot {
        internal int Number,Display,Width,Height;
        internal string Package,Preset;
        internal byte[] Buffer;
        internal string Stage="等待首帧";
        internal int Empty,Received,Expected,Frames,Pitch,LastError;
        internal bool Rgbx,Rebound,Hardware,Surface,ForceCopy;
        internal int SurfaceCause,Quiet;
        internal int ProducerFormat,BufferFormat,Waits;
        internal string Reader {get{return Surface?"Surface":Hardware?"HardwareBuffer":Rgbx?"RGBX":"RGBA";}}
        internal string FirstFailure;
        internal string Trace {
            get{return "屏幕 "+Display+" · "+Width+"×"+Height+" · "+Stage+" · "+Reader+
                (SurfaceCause==0?"":" · 切换前 "+SurfaceCause)+
                (FirstFailure==null?"":" · 初始 "+FirstFailure)+
                (ProducerFormat<=0?"":" · 生产格式 0x"+ProducerFormat.ToString("x"))+
                (BufferFormat<=0?"":" · 缓冲格式 0x"+BufferFormat.ToString("x"))+
                (LastError==0?"":" · 服务码 "+LastError)+
                " · 完整帧 "+Frames+" · 空响应 "+Empty+
                (Expected>0?" · 字节 "+Received+"/"+Expected+" · 行距 "+Pitch:"");}
        }
        internal volatile bool Released;
    }
    readonly object sync=new object();
    readonly Slot[] slots=new Slot[3];
    readonly Func<string,Stream> connect;
    Stream link;string monitor;bool recoverable,hardwareCap,surfaceCap,textCap;
    internal DisplayBus(Func<string,Stream> open=null){connect=open??Connect;}
    static Stream Connect(string monitor){
        Guid guid;
        if(!Guid.TryParseExact(monitor,"D",out guid))throw new IOException("缺少有效的显示通道标识。");
        var socket=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);
        try{
            socket.ReceiveTimeout=12000;socket.SendTimeout=4000;
            socket.Connect(new LocalPath(Path.Combine(Path.GetTempPath(),"vi-"+guid.ToString("N")+".vid")));
            var stream=new NetworkStream(socket,true);
            byte[] bytes=Encoding.ASCII.GetBytes("VD10\n");stream.Write(bytes,0,bytes.Length);
            return stream;
        }catch{socket.Dispose();throw;}
    }
    internal static int ReadInt(Stream s){
        var data=new byte[4];
        for(int pos=0;pos<4;){
            int n=s.Read(data,pos,4-pos);
            if(n==0)throw new EndOfStreamException("显示服务已断开。");
            pos+=n;
        }
        return (data[0]<<24)|(data[1]<<16)|(data[2]<<8)|data[3];
    }
    static void Put(byte[] b,int pos,int n){
        for(int j=3;j>=0;j--){b[pos+j]=(byte)n;n>>=8;}
    }
    int Command(int op,int slot,int a=0,int b=0,int c=0){
        byte[] buf=new byte[20];Put(buf,0,op);Put(buf,4,slot);Put(buf,8,a);Put(buf,12,b);Put(buf,16,c);
        link.Write(buf,0,20);return ReadInt(link);
    }
    void Reset(){
        for(int j=0;j<slots.Length;j++){
            if(slots[j]!=null){slots[j].Released=true;slots[j].Buffer=null;slots[j]=null;}
        }
        if(link!=null){link.Dispose();link=null;}
    }
    void Verify(Slot slot){
        if(slot.Released||slots[slot.Number]!=slot||link==null)throw new IOException("显示窗口已失效。");
    }
    internal Slot Open(string token,string package,string preset){
        lock(sync){
            if(monitor!=token){Reset();monitor=token;}
            int slot=Array.IndexOf(slots,null);
            if(slot<0)throw new IOException("本版最多同时打开 3 个应用窗口，请先关闭一个窗口。");
            try{
                if(link==null){
                    link=connect(token);
                    if(ReadInt(link)!=0x56443130||ReadInt(link)!=slots.Length)throw new IOException("VioDroid OS 显示服务版本不匹配。");
                    int caps=ReadInt(link);
                    if((caps&7)!=7)throw new IOException("VioDroid OS 显示服务版本不匹配。");
                    textCap=(caps&64)!=0;recoverable=(caps&8)!=0;hardwareCap=recoverable&&(caps&16)!=0;surfaceCap=hardwareCap&&(caps&32)!=0;
                }
                var item=new Slot{Number=slot,Package=package};slots[slot]=item;
                try{Configure(item,preset);return item;}
                catch(CaptureError){slots[slot]=null;item.Released=true;if(Array.TrueForAll(slots,x=>x==null))Reset();throw;}
            }catch(CaptureError){throw;}catch{Reset();throw;}
        }
    }
    internal void Configure(Slot slot,string preset){
        lock(sync){
            Verify(slot);
            int w=preset=="phone"?720:preset=="tablet"?1152:1440;
            int h=preset=="phone"?1280:preset=="tablet"?720:810;
            try{
                slot.Stage=slot.Display==0?"创建屏幕":"重设屏幕";
                int density=preset=="phone"?280:200;
                int id=Command(1,slot.Number,w,h,slot.Hardware?1024+density:slot.Rgbx?-density:density);
                if(recoverable&&id==-16){slot.LastError=id;throw new CaptureError("Android 无法创建图像读取器");}
                if(id<=0||(slot.Display!=0&&id!=slot.Display)||Array.Exists(slots,s=>s!=null&&s!=slot&&s.Display==id))throw new IOException("独立显示屏标识无效。");
                slot.Display=id;slot.Width=w;slot.Height=h;slot.Preset=preset;slot.Buffer=null;
                slot.Quiet=slot.Waits=0;slot.ForceCopy=false;
            }catch(CaptureError){throw;}catch{Reset();throw;}
        }
    }
    static string CaptureStage(int code){
        switch(code){
            case -11:return "取图时遇到不支持的操作";
            case -12:return "获取图像失败";
            case -13:return "读取图像平面失败";
            case -14:return "复制图像失败";
            case -15:return "显示服务接口不匹配";
            case -20:return "等待缓冲区就绪超时";
            case -21:return "获取硬件缓冲区失败";
            case -22:return "导入硬件缓冲区失败";
            case -23:return "转换为 32 位图像失败";
            case -24:return "复制位图失败";
            case -25:return "无法读取同步状态";
            case -26:return "准备独立画面失败";
            case -27:return "系统画面转换失败";
            case -28:return "系统画面接口不可用";
            case -31:return "系统未能复制独立画面";
            case -32:return "系统复制独立画面超时";
            case -33:return "独立显示屏尚无画面";
            case -34:return "系统拒绝读取此画面";
            case -35:return "系统无法写入目标位图";
            default:throw new InvalidDataException("未知取帧状态。");
        }
    }
    int CaptureFailure(Slot slot,int code,int reported){
        slot.Stage=CaptureStage(code);slot.LastError=code;
        if(slot.FirstFailure==null)slot.FirstFailure=slot.Reader+" "+code;
        if(reported>0){
            if(slot.Hardware)slot.BufferFormat=reported;
            else slot.ProducerFormat=reported;
        }
        if(surfaceCap&&slot.Hardware&&!slot.Surface&&
            ((code<=-20&&code>=-25)||code==-15||code==-11||code==-12)){
            // The failed Image has already been released. Read this same
            // Surface's last queued buffer, even if the app stays static.
            slot.Surface=slot.ForceCopy=true;slot.SurfaceCause=code;slot.Waits=0;
            return 0;
        }
        // On cold start the producer may not have posted anything yet.
        // Let the existing first-frame deadline handle NO_DATA, not three
        // rapid retries. Wait for the next queued frame after a forced read.
        if(slot.Surface&&code==-33&&slot.Frames==0)return 0;
        if(slot.Surface&&(code==-32||code==-33)&&++slot.Waits<=3){
            slot.ForceCopy=true;
            return 0;
        }
        if(code==-20&&slot.Hardware&&!slot.Surface&&++slot.Waits<=2)return 0;
        // A format identified as RGBX gets a direct read first. Otherwise
        // bypass CPU plane access entirely on R3. Never cycle back and forth.
        bool change=hardwareCap&&!slot.Hardware&&(code==-11||code==-13||code==-14);
        if(change||(!slot.Rebound&&code>=-14&&code<=-11)){
            bool oldRgbx=slot.Rgbx,oldHardware=slot.Hardware;
            slot.Rebound=true;
            if(change){
                slot.Hardware=!(code==-11&&reported==2&&!oldRgbx);
                slot.Rgbx=!slot.Hardware;
            }else if(code==-11&&!hardwareCap)slot.Rgbx=!oldRgbx;
            try{Configure(slot,slot.Preset);}
            catch(CaptureError){slot.Rgbx=oldRgbx;slot.Hardware=oldHardware;throw;}
            return 0;
        }
        throw new CaptureError("Android "+slot.Stage);
    }
    readonly byte[] discard=new byte[65536];
    internal int Frame(Slot slot,bool discardOnly=false){
        lock(sync){
            Verify(slot);
            try{
                slot.Stage="等待帧头";slot.Received=slot.Expected=slot.Pitch=0;
                int mode=!slot.Surface?0:slot.ForceCopy?2:1;
                slot.ForceCopy=false;
                int n=Command(2,slot.Number,mode);
                if(n==0){
                    slot.Empty++;slot.Quiet++;
                    if(surfaceCap&&slot.Hardware&&!slot.Surface&&slot.Frames==0&&slot.Quiet>=12){
                        slot.Surface=slot.ForceCopy=true;
                        return 0;
                    }
                    // Empty replies mean the transport still works. Give a silent
                    // producer one fresh surface, without relaunching the app.
                    if(recoverable&&slot.Empty>=36&&slot.Frames==0&&!slot.Rebound){
                        slot.Rebound=true;
                        Configure(slot,slot.Preset);
                    }
                    return 0;
                }
                slot.Quiet=0;
                if(hardwareCap&&n==-30){
                    int status=ReadInt(link),format=ReadInt(link);
                    return CaptureFailure(slot,status,format);
                }
                if(recoverable&&!hardwareCap&&n<=-11&&n>=-15)return CaptureFailure(slot,n,0);
                slot.Expected=n;slot.Stage="校验帧长度";
                if(n<0||n>16777216)throw new InvalidDataException("无效的视频帧。");
                slot.Stage="读取行距";
                int stride=ReadInt(link);slot.Pitch=stride;
                if(slot.Hardware){int format=ReadInt(link);if(format>0)slot.BufferFormat=format;}
                slot.Waits=0;slot.Stage="校验帧尺寸";
                if(stride<slot.Width*4||stride>slot.Width*4+4096||stride%4!=0||n<(slot.Height-1)*stride+slot.Width*4||n>slot.Height*stride)
                    throw new InvalidDataException("视频尺寸不匹配。");
                slot.Stage=discardOnly?"丢弃未确认帧":"接收像素";
                if(discardOnly){
                    int left=n;
                    while(left>0){
                        int bytes=link.Read(discard,0,Math.Min(left,discard.Length));
                        if(bytes==0)throw new EndOfStreamException();
                        left-=bytes;slot.Received+=bytes;
                    }
                    slot.Frames++;slot.Rebound=false;return stride;
                }
                if(slot.Buffer==null||slot.Buffer.Length!=stride*slot.Height)slot.Buffer=new byte[stride*slot.Height];
                int offset=0;
                while(offset<n){
                    int read=link.Read(slot.Buffer,offset,n-offset);
                    if(read==0)throw new EndOfStreamException();offset+=read;slot.Received=offset;
                }
                slot.Frames++;slot.Rebound=false;slot.Stage="转换像素";ToBgra(slot.Buffer);slot.Stage="绘制画面";return stride;
            }catch(CaptureError){throw;}catch{Reset();throw;}
        }
    }
    static unsafe void ToBgra(byte[] bytes){
        fixed(byte* ptr=bytes){
            uint* pixel=(uint*)ptr;
            for(int i=0;i<bytes.Length/4;i++){
                uint word=pixel[i];
                pixel[i]=0xff000000|(word&0xff00)|((word&255)<<16)|((word>>16)&255);
            }
        }
    }
    internal static byte[] EncodeText(string value){
        if(string.IsNullOrEmpty(value)||value.IndexOf('\0')>=0||value.Length>65536)throw new IOException("请输入非空文本，最多 64 KiB。");
        byte[] data=new UTF8Encoding(false,true).GetBytes(value.Replace("\r\n","\n").Replace('\r','\n'));
        if(data.Length>65536)throw new IOException("文本超过 64 KiB，请分段粘贴。");
        return data;
    }
    internal void Paste(Slot slot,string value,bool ctrlV){
        byte[] data=EncodeText(value);
        lock(sync){
            Verify(slot);
            if(!textCap)throw new IOException("请先升级到 VioDroid OS 1.0 R5。");
            byte[] header=new byte[20];
            Put(header,0,6);Put(header,4,slot.Number);Put(header,8,data.Length);Put(header,12,ctrlV?1:0);
            int result;
            try{
                link.Write(header,0,20);link.Write(data,0,data.Length);
                result=ReadInt(link);
            }catch(IOException){Reset();throw;}
            if(result!=1)throw new IOException(result<0?"Android 无法写入剪贴板。":"Android 拒绝了粘贴，请先点击输入框。");
        }
    }
    internal void Input(Slot slot,bool key,int action,int x,int y){
        lock(sync){
            Verify(slot);
            if(!key&&(x<0||y<0||x>=slot.Width||y>=slot.Height))return;
            int accepted;
            try{accepted=Command(key?4:3,slot.Number,action,x,y);}
            catch(IOException){Reset();throw;}
            if(accepted!=1)throw new IOException("Android 拒绝了输入。");
        }
    }
    internal void Close(Slot slot){
        lock(sync){
            if(slot==null||slot.Released||slots[slot.Number]!=slot)return;
            try{if(Command(5,slot.Number)!=1)Reset();}catch{Reset();}
            slot.Released=true;slots[slot.Number]=null;slot.Buffer=null;
            if(Array.TrueForAll(slots,s=>s==null))Reset();
        }
    }
    public void Dispose(){lock(sync)Reset();}
}
