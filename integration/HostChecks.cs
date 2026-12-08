using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

static class HostChecks {
    static readonly List<string> commands=new List<string>();
    static void Click(DependencyObject node){
        var button=node as Button;
        if(button!=null&&button.IsEnabled)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        foreach(var child in LogicalTreeHelper.GetChildren(node))
            if(child is DependencyObject)Click((DependencyObject)child);
    }
    [STAThread] public static void Main(string[] argv){
        var desktop=Assembly.LoadFrom(argv[0]);
        var shell=desktop.GetType("Shell");
        var body=shell.GetMethod("VioBody",BindingFlags.Static|BindingFlags.NonPublic);
        string home=argv[1],disk=new string('b',32);
        Directory.CreateDirectory(home);
        var flags=BindingFlags.Static|BindingFlags.NonPublic;
        var parse=shell.GetMethod("ApiAction",flags);
        var contract=desktop.GetType("VioContract");
        var validate=contract.GetMethod("Validate",flags);
        foreach(string command in new[]{"","--install-picker","--start","--stop","--open org.example.notes "+disk}){
            var request=parse.Invoke(null,new object[]{command});
            if(validate.Invoke(null,new[]{request})!=null)throw new Exception("Host API translation failed");
        }
        var bad=parse.Invoke(null,new object[]{"--open org.example;foo "+disk});
        if((string)validate.Invoke(null,new[]{bad})!="invalid")throw new Exception("Host validation failed");
        Console.WriteLine("PASS compiled desktop routes actions through v1 and refuses invalid input");
        Action<int> check=n=>{
            commands.Clear();
            var page=(FrameworkElement)body.Invoke(null,new object[]{home,new Action<string>(commands.Add),new Action(()=>commands.Add("reload"))});
            page.Measure(new Size(840,560));page.Arrange(new Rect(0,0,840,560));
            Click(page);
            if(commands.Count!=n||!commands.Contains("--install-picker")||!commands.Contains("")||!commands.Contains("--start")||!commands.Contains("--stop")||!commands.Contains("reload"))
                throw new Exception("Unexpected requests: "+string.Join(" ",commands));
        };
        check(5);Console.WriteLine("PASS empty Violet page, manager, start, stop and refresh");
        string index=Path.Combine(home,"catalog-index.json");
        File.WriteAllText(index,"{\"disk\":\""+disk+"\"}");
        File.WriteAllText(Path.Combine(home,"apps-"+disk+".json"),
            "[{\"Package\":\"org.example.notes\",\"Label\":\"Notes\",\"Launchable\":true},"+
            "{\"Package\":\"org.example.off\",\"Label\":\"No entry\",\"Launchable\":false},"+
            "{\"Package\":\"org.example;foo\",\"Label\":\"Invalid\",\"Launchable\":true}]");
        check(6);
        if(!commands.Contains("--open org.example.notes "+disk))throw new Exception("Invalid app request");
        Console.WriteLine("PASS only valid launchable packages sent with active disk identity");
        File.WriteAllText(index,"{\"schema\":77,\"disk\":\""+disk+"\"}");
        check(5);Console.WriteLine("PASS incompatible catalog schema refused");
        File.WriteAllText(index,"{\"disk\":\"../invalid\"}");
        check(5);Console.WriteLine("PASS malformed catalog index refused");
    }
}
