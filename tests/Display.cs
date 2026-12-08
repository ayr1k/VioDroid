using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading;

// Synthetic frames travel through the same child pipes, frame decoder, WPF bitmap
// and shutdown paths. This peer never starts a VM and is absent from release builds.
static partial class Checks {
    static bool Wait(Func<bool> until,int milliseconds){
        var time=Stopwatch.StartNew();
        while(!until()&&time.ElapsedMilliseconds<milliseconds){
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);Thread.Sleep(10);
        }
        return until();
    }
    static void Ipc(){
        var queue=new System.Collections.Concurrent.ConcurrentQueue<string[]>();
        string channel="VioDroid-test-"+Guid.NewGuid().ToString("N");
        var listener=new Thread(()=>Program.Listen(channel,()=>queue.Count<2,cmd=>queue.Enqueue(cmd))){IsBackground=true};
        listener.Start();
        using(var child=Process.Start(new ProcessStartInfo(Desktop.Exe,"--test-activation "+channel){UseShellExecute=false,CreateNoWindow=true})){
            if(!child.WaitForExit(16000))throw new TimeoutException("Activation client timed out");
            if(child.ExitCode!=0)throw new Exception("Activation client exit "+child.ExitCode);
            if(!listener.Join(3000))throw new TimeoutException("Received "+queue.Count+" of 2 valid activations");
            Verify(true,"activation from another Windows process");
        }
        var cmds=queue.ToArray();
        Verify(cmds.Length==2&&cmds[0].SequenceEqual(new[]{"--open",pkg,id})&&cmds[1].SequenceEqual(new[]{"--install",@"C:\Apps\应用 1.apk"}),"reject malformed requests and preserve Unicode path");
    }
}

// Run the real WPF transforms and Viewer packet writer with no child processes.
sealed partial class Viewer {
    internal Viewer(System.Windows.Controls.Image testSurface,int width,int height){
        surface=testSurface;w=width;h=height;ready=true;
    }
    internal byte[][] Packets(){
        var data=moves.ToArray();moves.Clear();lastMotion=null;return data;
    }
}
static partial class Checks {
    static int Axis(byte[] b,int offset){return 256*b[offset]+b[offset+1];}
    static void RotationChecks(){
        var state=PrimaryDisplay.Parse("running\nViewport EXTERNAL: displayId=4, orientation=1, logicalFrame=[0, 0, 720, 1280]\nViewport INTERNAL: displayId=0, orientation=3, logicalFrame=[0, 0, 800, 1280]\nSurfaceOrientation: 0");
        Verify(state.Turns==1&&state.Touch&&state.Width==800&&state.Height==1280,"sideways RFB maps to clockwise portrait, ignore external display");
        Verify(PrimaryDisplay.Parse("stopped\nSurfaceOrientation: 1").Turns==3&&PrimaryDisplay.Parse("").Turns==-1,"fallback orientation and unknown state");
        var image=new System.Windows.Controls.Image{Stretch=System.Windows.Media.Stretch.Uniform,
            Source=new System.Windows.Media.Imaging.WriteableBitmap(1280,800,96,96,System.Windows.Media.PixelFormats.Bgra32,null)};
        var panel=new System.Windows.Controls.Grid();panel.Children.Add(image);
        var viewer=new Viewer(image,1280,800);
        for(int turn=0;turn<4;turn++){
            bool portrait=turn%2!=0;
            int w=portrait?800:1280,h=portrait?1280:800;
            viewer.AlignPrimary(turn,true,w,h);
            var resize=viewer.Packets().Last();
            Verify(resize[0]==130&&Axis(resize,1)==w&&Axis(resize,3)==h,"logical input bounds after rotation "+turn);
            for(int pass=0;pass<2;pass++){
                double width=pass==0?534:907,height=pass==0?803:473;
                panel.Measure(new Size(width,height));panel.Arrange(new Rect(0,0,width,height));panel.UpdateLayout();
                double scale=Math.Min(width/w,height/h);
                Func<double,double,Point> at=(u,v)=>panel.TranslatePoint(new Point(width*.5+(u-.5)*scale*w,height*.5+(v-.5)*scale*h),image);
                foreach(var t in new[]{new Point(.04,.06),new Point(.96,.06),new Point(.50,.50),new Point(.04,.94),new Point(.96,.94)}){
                    Point point=at(t.X,t.Y);
                    if(!viewer.PointerAt(point,1,false)||!viewer.PointerAt(point,0,true))throw new Exception("visible tap rejected");
                    var taps=viewer.Packets();
                    if(taps.Length!=2||taps[0][0]!=144||taps[1][0]!=176||
                       Math.Abs(Axis(taps[0],1)/32767.0-t.X)*w>1.1||Math.Abs(Axis(taps[0],3)/32767.0-t.Y)*h>1.1)
                       throw new Exception("incorrect transformed touch "+turn+"/"+pass+" "+point);
                }
                Verify(!viewer.PointerAt(at(-.1,.4),1,false),"five tested taps within 1.1 logical pixels; reject padding "+turn+"/"+pass);
            }
        }
        viewer.PointerAt(new Point(image.ActualWidth*.5,image.ActualHeight*.5),1,false);
        viewer.PointerAt(new Point(image.ActualWidth*.6,image.ActualHeight*.5),1,true);
        viewer.AlignPrimary(0,true,1280,800);
        var drag=viewer.Packets().Select(packet=>(int)packet[0]).ToArray();
        Verify(drag.SequenceEqual(new[]{144,160,190,130}),"drag cancelled before rotating live input");
        int x=1000,y=16000;
        Verify(!PrimaryDisplay.TouchPoint(1280,800,800,1280,false,ref x,ref y)&&
            PrimaryDisplay.TouchPoint(1280,800,800,1280,true,ref x,ref y)&&x==0,"inner padding rejected and active drag clamped");
        viewer.AlignPrimary(1,false,0,0);viewer.Packets();
        viewer.PointerAt(new Point(image.ActualWidth*.25,image.ActualHeight*.5),1,false);
        viewer.PointerAt(new Point(image.ActualWidth*.25,image.ActualHeight*.5),0,true);
        var mouse=viewer.Packets();
        Verify(mouse.Length==2&&mouse[0][0]==1&&mouse[1][0]==0&&Math.Abs(Axis(mouse[0],3)-8192)<2,"rotated logical mouse fallback preserves release");
    }
    static void PlacementChecks(){
        string task="Display #13 (activities from top to bottom):\nDisplay #0 (activities from top to bottom):\n  * Task{1a #85 type=standard A=10129:"+pkg+" U=0 visible=true visibleRequested=true mode=fullscreen sz=1}\n    topResumedActivity=ActivityRecord{a u0 "+pkg+"/.Main t85}\n    * Hist  #0: ActivityRecord{a u0 "+pkg+"/.Main t85}\n";
        Verify(Session.MovableTask(task,pkg)==85,"match only a verified primary standard task");
        Verify(Session.MovableTask(task.Replace("U=0","U=1"),pkg)<0&&Session.MovableTask(task.Replace("standard","home"),pkg)<0&&Session.MovableTask(task.Replace("#0 (activities","#1 (activities"),pkg)<0,"reject home, another user and other secondary displays");
        Verify(Session.MovableTask(task+"    * Hist  #0: ActivityRecord{a u0 com.other.app/.Main t85}\n",pkg)<0&&Session.MovableTask(task.Replace("t85}","t88}"),pkg)<0,"reject mixed and mismatched tasks");
        int moves=0,starts=0,probes=0;
        var vm=new Session((op,raw)=>{
            var args=M(raw);CaptureGuard(op,args);
            string cmd=args.S("command");
            if(cmd.StartsWith("pm has-feature"))return M(new{code=0,stdout="true\nDisplay: mDisplayId=0\nDisplay: mDisplayId=12"});
            if(cmd.StartsWith("getprop init.svc.violetpointer"))return M(new{code=0,stdout="running\nViewport INTERNAL: displayId=0, orientation=3, logicalFrame=[0, 0, 800, 1280]"});
            if(cmd.StartsWith("cmd package"))return M(new{code=0,stdout=pkg+"/.Main"});
            if(cmd.StartsWith("dumpsys window displays"))return M(new{code=0,stdout=++probes>1?"Display: mDisplayId=13 rootTasks=0":""});
            if(cmd.StartsWith("am start")&&cmd.Contains("--display 13 --windowingMode 1")&&probes>=2){starts++;return M(new{code=0,stdout="Starting: Intent"});}
            if(cmd=="am display move-stack 85 13"){moves++;return M(new{code=0,stdout=""});}
            if(cmd.StartsWith("dumpsys activity activities"))return M(new{code=0,stdout=moves==0?task:"Display #13 (activities)\n topResumedActivity=ActivityRecord{a u0 "+pkg+"/.Main t85}"});
            throw new Exception("unexpected placement request: "+cmd);
        }){Disk=id,Birth="45"};
        Verify(vm.PlacementReason("失败",13).Contains("未列出目标屏")&&vm.PlacementReason("失败",12)=="失败","report unregistered display independently from missing app");
        Verify(vm.ReadPrimary().Turns==1,"guarded Android viewport query");
        vm.StartOn(pkg,13);
        Verify(starts==1&&moves==1,"wait for registration, move one reused task and recheck destination without relaunch");
        moves=0;
        Verify(vm.RecoverPlacement(pkg,13)&&moves==1&&starts==1,"recover post-splash primary task with no duplicate launch");
        vm.Apps.Add(new AppEntry{Package=pkg,Label="Notes",Launchable=true});
        vm.Record(pkg,"display-error","test screen 13","screen-13");vm.Record(pkg,"primary-requested");vm.ReadHistory();
        Verify(vm.History[pkg].Label.Contains("test screen 13")&&vm.History[pkg].Evidence=="screen-13","compatibility launch preserves independent failure reason");
    }
}
