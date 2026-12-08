using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;

static partial class Checks {
    // A fresh disk, no network, no external APK or host input. Never use the user's root.
    static int Boot(string iso,string qemu){
        Bridge.CheckEngine();
        string run=Path.Combine(Path.GetFullPath(".run"),"boot-"+Guid.NewGuid().ToString("N"));
        if(Directory.Exists(run))throw new IOException();
        Directory.CreateDirectory(run);Bridge.Root=run;
        Console.WriteLine("Sandbox "+Path.GetFileName(run));
        Environment.SetEnvironmentVariable("VD_TEST_BOOT","1");
        var vm=new Session(Bridge.Call);vm.Load();
        if(vm.Disk!=""||vm.Birth!="")throw new IOException();
        vm.Configure(iso,qemu,false,new Features{Audio=false});
        string disk=vm.Disk;
        var args=Bridge.Call("instance_plan",new{name=Bridge.Machine}).ItemsForBoot();
        int nic=Array.IndexOf(args,"-nic");
        if(vm.Online||nic<0||args[nic+1]!="none"||args.Count(t=>t=="-nic")!=1||args.Contains("-netdev")||args.Contains("-net"))
            throw new IOException("not isolated");
        Console.WriteLine("PASS fresh disk + -nic none + no audio");
        var time=Stopwatch.StartNew();
        try{
            vm.Ensure(disk);
            Console.WriteLine("PASS Android boot and service digest "+time.ElapsedMilliseconds+" ms");
            Console.WriteLine("Guest SDK "+vm.Device.Sdk+" ABI "+string.Join(",",vm.Device.Abis)+" native bridge "+vm.Device.BridgeName);
            using(var bus=new DisplayBus()){
                var slots=new DisplayBus.Slot[3];
                for(int i=0;i<slots.Length;i++){
                    slots[i]=bus.Open(vm.Monitor,"com.android.settings","phone");
                    Console.WriteLine("PASS guest display "+slots[i].Display);
                }
                var sample=new System.Collections.Generic.Dictionary<int,string>{{slots[0].Display,"com.android.settings"}};
                vm.StartOn("com.android.settings",slots[0].Display);
                int frames=0;
                for(int i=0;i<60;i++){
                    if(bus.Frame(slots[0])>0&&slots[0].Buffer.Where((x,k)=>k%4!=3).Any(x=>x!=0))frames++;
                    if(frames>=1)break;Thread.Sleep(100);
                }
                if(frames==0)throw new IOException("No nonblank settings frame");
                Console.WriteLine("PASS settings activity on assigned display and nonblank pixels");
                for(int n=0;n<4;n++){
                    Thread.Sleep(1700);
                    var state=vm.WatchDisplays(sample)[slots[0].Display];
                    Console.WriteLine("Settings monitor sample "+n+" "+state);
                    if(state!=ScreenState.Owned)throw new IOException("Settings moved: "+state);
                }
                bus.Close(slots[1]);bus.Close(slots[2]);bus.Close(slots[0]);
            }
        }catch{
            if(vm.Birth!=""){
                try{
                    var log=Bridge.Call("guest_exec",new{name=Bridge.Machine,if_disk_id=disk,if_birth=vm.Birth,
                        command="dumpsys activity activities | grep -E 'Display #|ResumedActivity|mFocusedApp|Hist  #' | head -60; dumpsys window displays | grep -E 'mDisplayId=|mCurrentFocus=|mFocusedApp=|mRotation=|mDisplayInfo=' | head -36; logcat -d -t 1500 | grep -iE 'viodroid|app_process|AndroidRuntime|VerifyError|NoSuchMethod|violetframes' | tail -65; true"});
                    Console.WriteLine(log.S("stdout"));
                }catch(Exception){}
            }
            throw;
        }finally{
            vm.Refresh();
            if(vm.Disk==disk&&vm.Birth!=""){
                string born=vm.Birth;
                try{vm.Stop();}catch{
                    vm.Refresh();
                    if(vm.Birth==born&&vm.Disk==disk){
                        Bridge.Call("instance_force_stop",new{name=Bridge.Machine,confirm=Bridge.Machine,if_birth=born,if_disk_id=disk});
                        for(int i=0;i<60&&vm.Birth!="";i++){Thread.Sleep(250);vm.Refresh();}
                    }
                }
            }
            if(vm.Birth!="")throw new IOException("Temporary guest still running");
            Console.WriteLine("PASS isolated guest stopped");
        }
        return 0;
    }
}
static class BootArgs {
    internal static string[] ItemsForBoot(this System.Collections.Generic.Dictionary<string,object> map){
        return ((System.Collections.IEnumerable)map["args"]).Cast<string>().ToArray();
    }
}
