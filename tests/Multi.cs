using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading.Tasks;

static partial class Checks {
    sealed class Peer:MemoryStream {
        internal int[] Width=new int[3],Height=new int[3],Reads=new int[3];
        internal int[] Inputs=new int[3];
        internal bool BadSize,Duplicate,Refuse,Truncate,FailConfig,Idle;
        internal int Error,Density,Configs,Format,Mode;
        readonly bool[] hardware=new bool[3];
        readonly bool metadata;
        internal Peer(int flags=7){metadata=(flags&16)!=0;Send(0x56443130);Send(3);Send(flags);Position=0;}
        internal Queue<string> Replay;
        internal int Rear,TextSlot,PendingBytes,Shortcut;
        internal string Pasted;
        internal void Send(int n){for(int j=3;j>=0;j--)base.WriteByte((byte)(n>>(8*j)));}
        public override void Write(byte[] buf,int offset,int count){
            if(PendingBytes>0){
                if(count!=PendingBytes)throw new IOException("unexpected payload");
                Pasted=new UTF8Encoding(false,true).GetString(buf,offset,count);
                PendingBytes=0;Send(Refuse?-1:1);Position=0;return;
            }
            if(count!=20)throw new Exception("wrong request");
            using(var input=new MemoryStream(buf,offset,count)){
                int cmd=DisplayBus.ReadInt(input),slot=DisplayBus.ReadInt(input);
                int a=DisplayBus.ReadInt(input),b=DisplayBus.ReadInt(input),c=DisplayBus.ReadInt(input);
                SetLength(0);Position=0;
                if(cmd==1){Density=c;Configs++;if(FailConfig){Send(-16);Position=0;return;}hardware[slot]=c>=1024;Width[slot]=a;Height[slot]=b;Send(Duplicate?12:12+slot);}
                else if(cmd==2){
                    Mode=a;
                    if(Replay!=null){
                        if(Replay.Count==0){Send(0);Position=0;return;}
                        string file=Replay.Dequeue();
                        if(a!=(file=="static"?2:0))throw new IOException("unexpected readback mode "+a);
                        var packet=File.ReadAllBytes(Path.Combine(root,"wire",file+".bin"));
                        base.Write(packet,0,packet.Length);Position=0;return;
                    }
                    int n=(Width[slot]+4)*Height[slot]*4;
                    if(Idle){Send(0);}else if(Error<0){if(metadata)Send(-30);Send(Error);if(metadata)Send(Format);}else if(BadSize){Send(int.MaxValue);}
                    else if(Reads[slot]++%4==0){
                        Send(n);Send((Width[slot]+4)*4);
                        if(hardware[slot])Send(Format);
                        int start=(int)Position;
                        SetLength(start+(Truncate?123:n));var bytes=GetBuffer();
                        bytes[start]=(byte)(35+slot);bytes[start+1]=44;bytes[start+2]=55;bytes[start+3]=255;
                    }else Send(0);
                }else if(cmd==3||cmd==4){Inputs[slot]++;Rear=c;Send(Refuse?0:1);}
                else if(cmd==6){TextSlot=slot;PendingBytes=a;Shortcut=b;}
                else if(cmd==5){Width[slot]=0;Send(1);}
                else throw new Exception("unknown packet");
                Position=0;
            }
        }
    }
    static void TaskChecks(){
        const string wechat="com.tencent.mm";
        string line="RootTask id=58 bounds=[0,0][720,1280] displayId=12 userId=0\n  configuration={...}\n  taskId=58: "+wechat+"/.ui.LauncherUI bounds=[0,0][720,1280] userId=0 visible=true topActivity=ComponentInfo{"+wechat+"/.ui.LauncherUI}\n";
        var empty=new Dictionary<int,string>();
        var task=TaskEvidence.Parse(line);
        Verify(task.Resolve(12,wechat,empty)==ScreenState.Owned,"visible WeChat task recognized without global focus");
        Verify(TaskEvidence.Parse(line.Replace("displayId=12","displayId=0")).Resolve(12,wechat,empty)==ScreenState.Primary,"root task on screen zero cannot authorize a separate window");
        Verify(TaskEvidence.Parse(line.Replace("visible=true","visible=false")).Resolve(12,wechat,empty)==ScreenState.Unknown,"hidden task alone cannot reveal content");
        Verify(TaskEvidence.Parse(line.Replace("userId=0","userId=10")).Resolve(12,wechat,empty)==ScreenState.Conflict,"reject different Android profile");
        Verify(TaskEvidence.Parse(line.Replace("ComponentInfo{com.tencent.mm","ComponentInfo{com.other.app")).Resolve(12,wechat,empty)==ScreenState.Other,"task base component cannot impersonate top activity");
        Verify(TaskEvidence.Parse(line+line.Replace(wechat,"org.example.other")).Resolve(12,wechat,empty)==ScreenState.Conflict,"mixed visible roots stay covered");
        Verify(TaskEvidence.Parse("Unknown command: stack").Resolve(12,wechat,empty)==ScreenState.Unknown,"unsupported stack command fails closed");
        string hist="Display #12 (activities from top to bottom):\n  * Hist  #0: ActivityRecord{c8 u0 "+wechat+"/.ui.LauncherUI t58}\n    mVisibleRequested=true mVisible=true mClientVisible=true reportedDrawn=true reportedVisible=true\n";
        var drawn=TaskEvidence.DrawnActivities(hist);
        Verify(TaskEvidence.Parse(line.Replace("visible=true","visible=false")).Resolve(12,wechat,drawn)==ScreenState.Conflict,"a newer hidden task invalidates old drawn evidence");
        Verify(TaskEvidence.DrawnActivities(hist.Replace("mVisibleRequested=true","mVisibleRequested=unknown")).Count==0,"unknown requested visibility stays covered");
        Verify(TaskEvidence.Parse("").Resolve(12,wechat,drawn)==ScreenState.Owned,"drawn activity can identify an unfocused display");
        Verify(TaskEvidence.DrawnActivities(hist.Replace("reportedVisible=true","reportedVisible=false")).Count==0&&
            TaskEvidence.DrawnActivities(hist.Replace("mVisible=true","mVisible=false")).Count==0,"requested and previously drawn activities are insufficient");
        Verify(TaskEvidence.DrawnActivities(hist.Replace("mVisibleRequested","Display #14\nmVisibleRequested")).Count==0,"visibility cannot bleed across displays");
        Verify(task.Resolve(12,wechat,new Dictionary<int,string>{{12,"com.other.app"}})==ScreenState.Conflict,"conflicting visible activity blocks input");
        int reads=0,stacks=0;
        var vm=new Session((op,a)=>{
            var args=M(a);CaptureGuard(op,args);
            if(op!="guest_exec"||args.S("if_birth")!="45"||args.S("if_disk_id")!=id)throw new Exception("missing guards");
            string cmd=args.S("command");
            if(cmd.StartsWith("dumpsys activity"))return M(new{code=0,stdout=++reads==1?hist+"  topResumedActivity=ActivityRecord{c8 u0 "+wechat+"/.ui.LauncherUI t58}":"Display #12 (activities)\nDisplay #14 (activities)"});
            if(cmd.StartsWith("dumpsys window"))return M(new{code=0,stdout=""});
            if(cmd.StartsWith("am stack list")){stacks++;return M(new{code=0,stdout=line});}
            if(cmd.Contains("pidof "+wechat+" "))return M(new{code=0,stdout="running"});
            throw new Exception(cmd);
        }){Disk=id,Birth="45"};
        var expected=new Dictionary<int,string>{{12,wechat}};
        Verify(vm.WatchDisplays(expected)[12]==ScreenState.Owned&&stacks==0,"healthy display avoids secondary probes");
        expected[14]="org.example.camera";
        var notes=new Dictionary<int,string>();
        for(int i=0;i<4;i++){
            var result=vm.WatchDisplays(expected,notes);
            if(result[12]!=ScreenState.Owned||result[14]!=ScreenState.Unknown)throw new Exception("window mix-up");
        }
        Verify(stacks==4&&!notes[14].Contains(wechat)&&!notes[12].Contains(".ui."),"four missing focus samples stay live with one shared task query per tick and no raw window titles");
        Verify(vm.Diagnose(wechat,ScreenState.Unknown)==ScreenState.Background,"a running process alone cannot authorize video or input");
    }
    static void WatchChecks(){
        TaskChecks();
        var empty=new Dictionary<int,string>();
        var other=new Dictionary<int,string>{{12,"org.other.task"}};
        var focus=new Dictionary<int,string>{{12,pkg}};
        string surface="  Window #3 Window{345ac u0 "+pkg+"/.Main}:\n    mDisplayId=12 rootTaskId=9\n    mOwnerUid=10020 package="+pkg+" appop=NONE\n    mHasSurface=true\n    isOnScreen=true\n    isVisible=true\n";
        var visible=Session.VisibleOwners(surface);
        Verify(Session.Locate(12,pkg,empty,empty,visible,"")==ScreenState.Owned,"visible app retained without resumed activity or window focus");
        Verify(Session.Locate(12,pkg,other,focus,visible,"")==ScreenState.Owned,"visible focused window corrects stale resumed entry");
        Verify(Session.Locate(12,pkg,empty,focus,other,"")!=ScreenState.Owned,"foreign surface overrides a stale focus");
        Verify(Session.Locate(12,pkg,other,focus,empty,"")==ScreenState.Other,"conflicting window needs visible owner");
        Verify(Session.Locate(12,pkg,empty,empty,empty,"")==ScreenState.Unknown,"missing focus distinct from confirmed departure");
        Verify(Session.Locate(12,pkg,empty,other,visible,"")==ScreenState.Other,"cannot reveal an unrelated foreground");
        Verify(Session.Locate(12,pkg,empty,new Dictionary<int,string>{{0,pkg}},empty,"")==ScreenState.Primary,"detect migration to primary screen");
        Verify(Session.Locate(12,pkg,new Dictionary<int,string>{{19,pkg}},empty,empty,"")==ScreenState.Elsewhere,"detect migration to another secondary screen");
        Verify(Session.VisibleOwners(surface.Replace("isVisible=true","isVisible=false")).Count==0&&
               Session.VisibleOwners(surface.Replace("mDisplayId=12","mDisplayId=0")).Count==0,"ignore hidden and primary surfaces");
        Verify(Session.VisibleOwners(surface+surface.Replace(pkg,"org.other.task"))[12]==""&&
               Session.VisibleOwners(surface.Replace("u0 ","u10 "))[12]=="","mixed owners and other users never prove ownership");
        string picker="com.android.documentsui";
        var active=new Dictionary<int,string>{{12,picker}};
        string hist="Display #12 (activities from top to bottom):\n  * Hist  #1: ActivityRecord{a u0 "+picker+"/.Picker t24}\n  * Hist  #0: ActivityRecord{b u0 "+pkg+"/.Main t24}";
        Verify(Session.Locate(12,pkg,active,empty,empty,hist)==ScreenState.Owned,"system file picker in app's own task");
        Verify(Session.Locate(12,pkg,active,empty,empty,hist.Replace("Main t24","Main t9"))==ScreenState.Other,"unrelated file picker blocked");
        var mock=new Session((op,a)=>{
            var args=M(a);CaptureGuard(op,args);
            if(op!="guest_exec"||args.S("if_birth")!="45"||args.S("if_disk_id")!=id)throw new Exception("unguarded watch");
            string cmd=args.S("command");
            if(cmd.StartsWith("dumpsys activity"))return M(new{code=0,stdout="Display #12 (activities)\nDisplay #0 (activities)"});
            if(cmd.StartsWith("dumpsys window displays"))return M(new{code=0,stdout=""});
            if(cmd.StartsWith("dumpsys window windows"))return M(new{code=0,stdout=surface});
            if(cmd.Contains("pidof "+pkg+" "))return M(new{code=0,stdout="missing\n"});
            throw new Exception("unexpected watch call");
        }){Birth="45",Disk=id};
        Verify(Session.VisibleOwners(surface.Replace("u0 ","u0 package=org.spoof.title ").Replace("mOwnerUid=10020","unused=10020"))[12]=="","window title cannot supply owner metadata");
        Verify(mock.WatchDisplays(focus)[12]==ScreenState.Owned,"full watch retries using scoped visible surfaces");
        Verify(mock.Diagnose(pkg,ScreenState.Unknown)==ScreenState.NoProcess&&mock.Diagnose(pkg,ScreenState.Primary)==ScreenState.Primary,"process check limited to uncertain ownership");
    }
    static void ReplayFrames(){
        if(!Directory.Exists(Path.Combine(root,"wire")))return;
        foreach(bool timeout in new[]{false,true}){
            var packets=timeout?new[]{"bgra","pending","static"}:new[]{"bgra","emptyFence"};
            var peer=new Peer(63){Replay=new Queue<string>(packets)};
            using(var bus=new DisplayBus(t=>peer)){
                var runtime=new Session((op,args)=>{throw new Exception("no engine");});
                var app=new AppEntry{Package="org.example.capture",Label="Frame check",Launchable=true};
                var view=new AppWindow(new Dashboard(runtime,bus),runtime,app){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
                view.Show();
                var port=bus.Open("test",app.Package,"phone");view.Connect(port);
                Verify(Wait(()=>view.Streaming,4000)&&!view.CanRecover&&port.Frames==1&&port.Surface==timeout,
                    "DEX packets reach WPF first frame: "+(timeout?"pending fence then same-surface readback":"empty fence"));
                Verify(port.Buffer.Length==3686400&&port.Buffer[0]==55&&port.Buffer[2]==35&&port.Buffer[3686399]==255,
                    "WPF receives full 720x1280 frame with correct color order");
                view.Close();
            }
        }
    }
    static void SurfaceChecks(){
        ReplayFrames();
        string[] packages={"com.tencent.mm","com.amaze.filemanager","me.weishu.kernelsu","com.termux"};
        int[] empties={170,5,3,24};
        for(int i=0;i<packages.Length;i++){
            var peer=new Peer(63);
            using(var bus=new DisplayBus(t=>peer)){
                var screen=bus.Open("R4",packages[i],"phone");int original=screen.Display;
                peer.Idle=true;
                for(int j=0;j<empties[i];j++)bus.Frame(screen);
                peer.Idle=false;peer.Format=5;peer.Error=-11;
                Verify(bus.Frame(screen)==0&&screen.Hardware&&screen.ProducerFormat==5,"BGRA producer identified after "+empties[i]+" idle replies, "+packages[i]);
                peer.Error=-20;peer.Format=0;
                int configs=peer.Configs;
                Verify(bus.Frame(screen)==0&&screen.Surface&&screen.ForceCopy,"true timeout selects same-surface recovery "+packages[i]);
                peer.Error=0;
                Verify(bus.Frame(screen)>0&&peer.Mode==2&&screen.Buffer[2]==35&&screen.Frames==1&&screen.Display==original&&peer.Configs==configs,"static last queued frame recovered without restart "+packages[i]);
                Verify(bus.Frame(screen)==0&&peer.Mode==1&&!screen.ForceCopy,"normal incremental acquisition after recovery "+packages[i]);
            }
        }
        var probe=new Peer(63);
        using(var bus=new DisplayBus(t=>probe)){
            var first=bus.Open("R4",pkg,"phone");
            var other=bus.Open("R4","org.example.other","phone");
            probe.Error=-11;probe.Format=5;bus.Frame(first);
            probe.Error=-22;bus.Frame(first);
            probe.Error=0;probe.Format=0;
            Verify(bus.Frame(first,true)>0&&probe.Mode==2&&first.Buffer==null&&probe.Position==probe.Length,"surface fallback still discards unverified frames");
            Verify(bus.Frame(other)>0&&probe.Mode==0&&!other.Surface,"fallback does not change adjacent slot");
            probe.Error=-32;
            for(int i=0;i<3;i++)bus.Frame(first);
            Reject(()=>bus.Frame(first),"bounded platform readback retries");
            Verify(!other.Released&&first.Trace.Contains("-32")&&first.Trace.Contains("0x5"),"local surface failure preserves producer evidence and other window");
            probe.Error=-34;
            Reject(()=>bus.Frame(first),"refused content never falls back to shared screen");
        }
        var idle=new Peer(63);
        using(var bus=new DisplayBus(t=>idle)){
            var port=bus.Open("R4",pkg,"phone");
            idle.Error=-11;idle.Format=5;bus.Frame(port);idle.Idle=true;
            for(int i=0;i<12;i++)bus.Frame(port);
            idle.Idle=false;idle.Error=-33;
            Verify(bus.Frame(port)==0&&idle.Mode==2&&port.Surface,"no queued updates still gets one explicit readback");
            for(int i=0;i<8;i++)bus.Frame(port);
            idle.Error=0;
            Verify(bus.Frame(port)>0&&idle.Mode==1&&port.Surface,"cold-start NO_DATA waits for producer instead of aborting early");
        }
    }
    static void HardwareChecks(){
        SurfaceChecks();
        var peer=new Peer(31);
        using(var bus=new DisplayBus(t=>peer)){
            var first=bus.Open("R3","com.tencent.mm","phone");
            var second=bus.Open("R3","org.example.second","tablet");
            var third=bus.Open("R3","org.example.third","desktop");
            int original=first.Display;
            peer.Idle=true;
            Verify(bus.Frame(first)==0&&first.Empty==1,"first reply idle on 720x1280");
            peer.Idle=false;peer.Error=-11;peer.Format=2;
            Verify(bus.Frame(first)==0&&first.Rgbx&&!first.Hardware&&peer.Density==-280,"explicit RGBX requests direct matching reader");
            peer.Format=5;
            Verify(bus.Frame(first)==0&&first.Hardware&&!first.Rgbx&&peer.Density==1304&&first.Display==original,"second -11 retains display and selects PRIVATE reader");
            peer.Error=0;
            Verify(bus.Frame(first)>0&&first.Buffer[0]==55&&first.Buffer[2]==35&&first.Buffer[3]==255&&first.Frames==1&&first.Trace.Contains("0x5"),"hardware metadata is never interpreted as pixel data");
            Verify(bus.Frame(second)>0&&bus.Frame(third)>0&&!second.Hardware&&!third.Hardware&&second.Buffer[2]==36&&third.Buffer[2]==37,"other two slots retain their own pixels");
            bus.Configure(first,"tablet");
            Verify(peer.Density==1224&&first.Hardware&&first.Display==original,"resize retains hardware reader and original display");
            peer.Error=-22;
            Reject(()=>bus.Frame(first),"hardware import error stops at its own stage");
            Verify(!first.Released&&!third.Released&&first.Trace.Contains("初始 RGBA -11")&&first.Trace.Contains("服务码 -22"),"both failure stages are retained");
            peer.Error=-13;peer.Format=0;
            Verify(bus.Frame(second,true)==0&&second.Hardware,"plane access failure bypasses direct read");
            peer.Error=-20;
            Verify(bus.Frame(second,true)==0&&bus.Frame(second,true)==0,"two unsignaled frames are dropped");
            Reject(()=>bus.Frame(second,true),"bounded fence waits");
            peer.Error=-11;
            Verify(bus.Frame(third)==0&&third.Hardware,"unknown producer format skips blind RGBX guess");
            peer.Error=0;peer.Format=4;peer.Reads[2]=0;
            Verify(bus.Frame(third,true)>0&&third.Buffer==null&&third.BufferFormat==4&&peer.Position==peer.Length,"private frames consumed without revealing pixels during ownership gap");
        }
    }
    static void CaptureChecks(){
        HardwareChecks();
        var peer=new Peer(15);
        using(var bus=new DisplayBus(t=>peer)){
            var first=bus.Open("run",pkg,"phone");
            var other=bus.Open("run","org.example.other","tablet");
            int initial=first.Display;
            peer.Error=-11;
            Verify(bus.Frame(first)==0&&first.Rgbx&&peer.Density==-280&&first.Display==initial&&first.Buffer==null,"format mismatch replaces only reader on original display");
            int calls=peer.Configs;
            Reject(()=>bus.Frame(first),"persistent format mismatch surfaces instead of looping");
            Verify(peer.Configs==calls&&!first.Released&&!other.Released&&first.Trace.Contains("-11"),"recoverable failure preserves both handles and original diagnostic");
            peer.Error=0;
            Verify(bus.Frame(other)>0&&bus.Frame(first)>0&&first.Frames==1&&!first.Rebound,"other display and retried RGBX deliver complete frames");
            bus.Configure(first,"tablet");
            Verify(peer.Density==-200&&first.Display==initial,"resize preserves working format");
            peer.Error=-13;
            Verify(bus.Frame(first,true)==0&&peer.Density==-200,"read failure rebinds writer without revealing an unverified frame");
            peer.Error=-15;
            Reject(()=>bus.Frame(other),"linkage error is reported without rebinding");
            Verify(!other.Released&&other.Stage.Contains("接口"),"linkage error identified");
            peer.FailConfig=true;
            Reject(()=>bus.Open("run","org.example.extra","phone"),"reader allocation rejection remains local");
            peer.FailConfig=false;peer.Error=0;
            Verify(bus.Open("run","org.example.extra","phone").Number==2&&!first.Released&&!other.Released,"rejected reader does not consume a slot");
        }
        var idlePeer=new Peer(15){Idle=true};
        using(var bus=new DisplayBus(t=>idlePeer)){
            var port=bus.Open("run",pkg,"phone");
            for(int i=0;i<70;i++)bus.Frame(port,true);
            Verify(port.Empty==70&&idlePeer.Configs==2&&port.Buffer==null,"empty first-frame replies trigger exactly one surface replacement");
            idlePeer.Idle=false;
            Verify(bus.Frame(port)>0&&port.Frames==1&&port.Display==12,"first frame after silent producer recovery");
        }
        var shortPeer=new Peer(15){Truncate=true};
        using(var broken=new DisplayBus(t=>shortPeer)){
            var port=broken.Open("run",pkg,"phone");
            try{broken.Frame(port);throw new Exception("truncated frame accepted");}
            catch(EndOfStreamException ex){
                Verify(port.Released&&port.Display==12&&port.Trace.Contains("123/")&&port.Frames==0&&
                    AppWindow.FrameProblem(ex,port).Contains("提前关闭"),"partial frame preserves display ID and exact byte offset after disconnect");
            }
            var error=new IOException("sensitive string",new SocketException((int)SocketError.TimedOut));
            Verify(AppWindow.FrameProblem(error,port).Contains("超时")&&!AppWindow.FrameProblem(error,port).Contains("sensitive"),"safe socket timeout category");
        }
        var failed=new Peer(15){Truncate=true};
        using(var bus=new DisplayBus(t=>failed)){
            var runtime=new Session((op,args)=>{throw new Exception("no live calls");}){Disk=id};
            var sample=new AppEntry{Package=pkg,Label="Notes",Launchable=true};
            runtime.Apps.Add(sample);
            var view=new AppWindow(new Dashboard(runtime,bus),runtime,sample){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
            view.Show();view.Connect(bus.Open("run",pkg,"phone"));
            view.Observe(ScreenState.Unknown);view.Observe(ScreenState.Background);
            Verify(Wait(()=>view.NeedsVideoReset&&view.CanRecover,3500),"zero frames plus missing owner resolves to stream failure in WPF");
            view.Observe(ScreenState.Background);
            var result=runtime.History[pkg];
            Verify(result.Reason.Contains("提前关闭")&&result.Evidence.Contains("屏幕 12")&&result.Evidence.Contains("123/")&&!view.Streaming,"monitor cannot replace the precise first-frame failure");
            view.Close();
        }
        var legacy=new Peer(7){Error=-11};
        using(var bus=new DisplayBus(t=>legacy)){
            var slot=bus.Open("run",pkg,"phone");Reject(()=>bus.Frame(slot),"legacy protocol cannot negotiate alternate density");
            Verify(slot.Released&&legacy.Configs==1,"invalid legacy packet resets stream");
        }
    }
    static void View(){
        CaptureChecks();
        WatchChecks();
        var peer=new Peer();var bus=new DisplayBus(token=>peer);
        var runtime=new Session((op,args)=>{throw new Exception("no real guest calls");});
        var host=new Dashboard(runtime,bus);
        var windows=new List<AppWindow>();var slots=new List<DisplayBus.Slot>();
        for(int i=0;i<3;i++){
            var app=new AppEntry{Package="org.example.sample"+i,Label="Window "+i,Launchable=true};
            var w=new AppWindow(host,runtime,app){Opacity=0,ShowActivated=false,ShowInTaskbar=false,Width=426,Height=730};
            windows.Add(w);w.Show();
            Verify(!w.Attached,"no default Android display before confirmation "+i);
            var slot=bus.Open("test",app.Package,"phone");slots.Add(slot);w.Connect(slot);
        }
        Verify(Wait(()=>windows.All(x=>x.Streaming),6500),"three simultaneous WPF frame streams");
        Verify(slots.Select(s=>s.Display).Distinct().Count()==3,"distinct display IDs");
        Verify(slots.All(s=>s.Buffer[2]==35+s.Number&&s.Buffer[0]==55&&s.Buffer[3]==255),"per-window pixels and RGBA conversion with padding");
        Reject(()=>bus.Open("test","fourth","phone"),"no fourth assignment");
        for(int j=0;j<3;j++){bus.Input(slots[j],false,0,13,15);bus.Input(slots[j],true,1,4,0);}
        Verify(peer.Inputs.All(n=>n==2),"pointer and key traffic to three separate slots");
        bus.Input(slots[1],false,0,-1,20);Verify(peer.Inputs[1]==2,"out of bounds touch ignored");
        peer.Refuse=true;Reject(()=>bus.Input(slots[0],true,0,4,0),"guest refusal surfaced");peer.Refuse=false;
        Verify(slots.All(port=>!port.Released),"rejected input preserves other windows");
        windows[1].WindowState=WindowState.Minimized;
        Wait(()=>false,250);int old=peer.Reads[1];
        Wait(()=>false,400);Verify(peer.Reads[1]==old&&windows[1].Attached,"minimize suspends only one stream");
        windows[1].BringBack();Verify(Wait(()=>windows[1].Streaming,3500),"restore resumes frame delivery");
        windows[1].Width=920;windows[1].Height=620;
        Verify(Wait(()=>slots[1].Preset=="tablet"&&windows[1].Streaming,4000)&&slots[2].Preset=="phone","resize scoped to one display");
        int prior=peer.Inputs[1];windows[1].Close();
        Verify(Wait(()=>slots[1].Released,3000),"release closes just one display");
        var next=bus.Open("test","org.example.newapp","phone");
        Reject(()=>bus.Input(slots[1],true,0,55,0),"retired input rejected after slot reuse");
        Verify(next.Number==1&&peer.Inputs[1]==prior&&windows[2].Streaming&&windows[0].Streaming,"no cross-window input after reuse");
        bus.Close(next);
        windows[0].Observe(ScreenState.Other);Verify(!windows[0].Streaming,"wrong foreground covered");
        windows[0].Observe(ScreenState.Owned);Verify(Wait(()=>windows[0].Streaming,2000),"correct task resumes");
        var view=windows[0];
        view.Observe(ScreenState.Unknown);
        Verify(!view.Streaming&&!view.CanRecover&&view.Attached,"brief missing sample freezes input without closing");
        int pausedAt=peer.Reads[0];var originalBuffer=slots[0].Buffer;
        Verify(Wait(()=>peer.Reads[0]>=pausedAt+5,4500)&&!view.Streaming&&slots[0].Buffer==originalBuffer&&windows[2].Streaming,"blocked display drains while the other keeps rendering");
        view.Observe(ScreenState.Owned);
        Verify(Wait(()=>view.Streaming,3000)&&!view.CanRecover&&slots[0].Buffer!=originalBuffer,"transient focus gap recovers without a relaunch");
        for(int i=0;i<6;i++)view.Observe(ScreenState.Other);
        Verify(view.CanRecover&&!view.Streaming&&view.Attached&&windows[2].Streaming,"six missed polls preserve the window with in-place recovery");
        Shot(view,"recovery");view.Show();
        view.BeginRetry();view.Observe(ScreenState.Owned);
        Verify(view.Recovering&&!view.Streaming,"late observation cannot uncover retry");
        view.EndRetry("暂时无法确认应用所在的窗口");
        Verify(view.CanRecover&&!view.Streaming,"failed retry keeps recovery actions");
        view.BeginRetry();view.EndRetry(null);
        Verify(Wait(()=>view.Streaming,3000)&&!view.CanRecover,"retry waits for fresh frame and resumes");
        view.Observe(ScreenState.Unknown);view.Observe(ScreenState.NoProcess);
        Verify(view.CanRecover&&view.Attached,"missing process keeps manual recovery available");
        view.Observe(ScreenState.Owned);
        Verify(Wait(()=>view.Streaming,3000)&&!view.CanRecover,"automatic return restores existing window");
        windows[0].Close();windows[2].Close();
        Verify(Wait(()=>slots.All(s=>s.Released),3000),"last close releases guest display resources");
        var drainPeer=new Peer();
        using(var drainBus=new DisplayBus(t=>drainPeer)){
            var screen=drainBus.Open("probe",pkg,"phone");
            Verify(drainBus.Frame(screen,true)>0&&screen.Buffer==null&&drainPeer.Position==drainPeer.Length,"discard reads whole frame without a presentable buffer");
            drainPeer.BadSize=true;
            Reject(()=>drainBus.Frame(screen,true),"discard path validates frame size before reading");
        }
        using(var partialBus=new DisplayBus(t=>new Peer(3)))Reject(()=>partialBus.Open("test","p","phone"),"reject missing guest keyboard capability");
        var malformed=new Peer{BadSize=true};
        using(var broken=new DisplayBus(t=>malformed)){
            var port=broken.Open("token","one","phone");
            Reject(()=>broken.Frame(port),"oversized frame rejected before allocation");Verify(port.Released,"protocol failure invalidates handles");
        }
        using(var duplicate=new DisplayBus(t=>new Peer{Duplicate=true})){
            duplicate.Open("token","a","tablet");
            Reject(()=>duplicate.Open("token","b","tablet"),"duplicate display ID refused");
        }
        var map=Session.ParseTasks("Display #0 (activities)\n topResumedActivity=ActivityRecord{bb u0 com.android.launcher3/.Home}\nDisplay #13 (activities)\n topResumedActivity=ActivityRecord{ac u0 org.example.two/.Main t8}\nDisplay #15 (activities)\n  mFocusedApp=ActivityRecord{abc u0 org.example.one/.Main t9}");
        Verify(map.Count==2&&map[13]=="org.example.two"&&map[15]=="org.example.one","foreground mapped by display, excluding default");
        Verify(TaskIdentity.Id(pkg)!=TaskIdentity.Id("org.example.other"),"distinct taskbar identity");
        LocalSocketTest();FeaturesCheck();
    }
    static void LocalSocketTest(){
        string guid=Guid.NewGuid().ToString("D");
        string path=Path.Combine(Path.GetTempPath(),"vi-"+Guid.Parse(guid).ToString("N")+".vid");
        try{
            using(var server=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified)){
                server.Bind(new DisplayBus.LocalPath(path));server.Listen(1);
                var service=Task.Run(()=>{
                    using(var s=server.Accept())using(var io=new NetworkStream(s,true)){
                        io.ReadTimeout=4000;var data=new BinaryReader(io).ReadBytes(5);
                        if(Encoding.ASCII.GetString(data,0,5)!="VD10\n")throw new IOException("no hello");
                        io.Write(data,0,4);io.Write(new byte[]{0,0,0,3,0,0,0,7},0,8);
                        if(DisplayBus.ReadInt(io)!=1||new BinaryReader(io).ReadBytes(16).Length!=16)throw new IOException("no config");
                        io.Write(new byte[]{0,0,0,12},0,4);
                    }
                });
                using(var client=new DisplayBus()){
                    Verify(client.Open(guid,"org.example.hello","phone").Display==12,"wait for guest greeting over real AF_UNIX");
                }
                Verify(service.Wait(5000),"AF_UNIX on Windows across real local sockets");
            }
        }finally{if(File.Exists(path))File.Delete(path);}
    }
    static void TextChecks(){
        var peer=new Peer(127);
        using(var bus=new DisplayBus(t=>peer)){
            var a=bus.Open("VD5",pkg,"phone");
            var b=bus.Open("VD5","org.example.other","phone");
            bus.Input(a,true,0,29,AppWindow.Meta(System.Windows.Input.ModifierKeys.Shift,true));
            Verify(peer.Rear==0x100001,"keyboard wire preserves shift and caps lock");
            bus.Paste(b,"中文测试 🌸\r\nHello",true);
            Verify(peer.TextSlot==1&&peer.Pasted=="中文测试 🌸\nHello"&&peer.Shortcut==1,"Ctrl+V UTF-8 on the second display");
            bus.Paste(a,"混合IME 123",false);
            Verify(peer.TextSlot==0&&peer.Pasted=="混合IME 123"&&peer.Shortcut==0,"IME commit uses the originating slot");
            bus.Paste(a,new string('x',65536),false);
            Verify(peer.Pasted.Length==65536,"64 KiB text boundary");
            Reject(()=>bus.Paste(b,new string('界',21846),true),"reject oversized UTF-8");
            Reject(()=>bus.Paste(b,"abc\0",true),"reject embedded NUL");
            peer.Refuse=true;Reject(()=>bus.Paste(b,"err",true),"binder rejection surfaces");
            peer.Refuse=false;bus.Close(a);
            Reject(()=>bus.Paste(a,"stale",true),"retired display cannot receive text");
            bus.Paste(b,"ok",false);Verify(peer.Pasted=="ok"&&peer.TextSlot==1,"next paste survives another display closing");
        }
        using(var bus=new DisplayBus(t=>new Peer(63))){
            var old=bus.Open("VD4",pkg,"phone");
            Reject(()=>bus.Paste(old,"old",true),"R4 cannot receive variable size text packets");
        }
        var ctrl=System.Windows.Input.ModifierKeys.Control;var shift=System.Windows.Input.ModifierKeys.Shift;
        Verify(AppWindow.PasteGesture(System.Windows.Input.Key.V,ctrl)&&AppWindow.PasteGesture(System.Windows.Input.Key.V,ctrl|shift)
            &&AppWindow.PasteGesture(System.Windows.Input.Key.Insert,shift)&&!AppWindow.PasteGesture(System.Windows.Input.Key.V,shift),"only explicit paste gestures");
    }
    static void FeaturesCheck(){
        TextChecks();
        string value=null;bool suspended=false;
        var r=new Session((op,input)=>{
            var a=M(input);
            switch(op){
                case "instance_pause":case "instance_resume":
                    if(a.S("if_birth")!="172")throw new Exception("identity");suspended=op=="instance_pause";return M(new{});
                case "android_clipboard_set":value=a.S("text");return M(new{written=true});
                case "android_clipboard_get":return M(new{text=value});
                case "guest_push":
                    using(var f=File.OpenRead(Path.Combine(Bridge.Home,"inbox",a.S("file"))))return M(new{sha256=Bridge.Hash(f),guest_path="/sdcard/Download/Violet/qa/"+a.S("filename")});
                case "guest_exec":
                    if(a.S("command").Contains("notification"))return M(new{code=0,stdout="0|org.example.notes|7|test\n0|other.app|2|test"});
                    if(a.S("command").Contains("media_session"))return M(new{code=0,stdout="state=3"});
                    throw new Exception("unexpected call");
                default:throw new Exception("unexpected op");
            }
        });
        r.Birth="172";r.Disk=id;r.Apps.Add(new AppEntry{Package=pkg,Label="Notes"});
        r.Pause(true);Verify(suspended&&r.Paused,"pause with exact process identity");r.Pause(false);Verify(!suspended&&!r.Paused,"resume prior to guest operations");
        Verify(r.MediaPlaying(),"active playback detected");
        Verify(r.Notifications().SetEquals(new[]{pkg+"|7"}),"notification restricted to known packages and IDs");
        Reject(()=>r.SendText("private"),"clipboard disabled by default");Reject(()=>r.Push("private"),"file drop disabled by default");
        r.Options.Clipboard=true;r.Options.Drop=true;r.SendText("中文输入 🌸");Verify(r.ReceiveText()=="中文输入 🌸","explicit Unicode transfer");Reject(()=>r.SendText(new string('界',1025)),"UTF-8 text bound");
        string path=Path.Combine(root,"传输 example.txt");File.WriteAllText(path,"test data");
        Verify(r.Push(path).EndsWith("传输 example.txt")&&Directory.GetFiles(Path.Combine(Bridge.Home,"inbox")).Length==0,"file SHA and temporary cleanup");
    }
}
