using System;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed class AndroidDevice {
    internal string[] Abis;
    internal string Sdk,BridgeName,Graphics;
    internal bool NativeBridge {get{return BridgeName!=""&&BridgeName!="0"&&BridgeName!="false";}}
    internal static AndroidDevice Read(Map info){
        var result=new AndroidDevice{Sdk=info.S("sdk").Trim(),BridgeName=info.S("native_bridge").Trim(),
            Graphics=info.S("graphics").Trim(),Abis=info.S("abis").Split(',').Select(x=>x.Trim()).Where(x=>x!="").ToArray()};
        if(result.Sdk!="33"||!result.Abis.Contains("x86_64"))
            throw new IOException("当前客体不是受支持的 Android 13 x86_64 系统。");
        return result;
    }
    internal bool Accepts(string[] abis){
        return abis.Length==0||abis.Any(a=>Abis.Contains(a)&&(a=="x86_64"||a=="x86"||
            (NativeBridge&&(a=="arm64-v8a"||a=="armeabi-v7a"||a=="armeabi"))));
    }
    internal static string Describe(string[] abis,AndroidDevice device){
        if(abis.Length==0)return "未发现原生库，兼容性取决于 Android 版本与应用依赖。";
        if(device!=null&&!device.Accepts(abis))return "当前系统未提供所需架构，请选择 x86_64 或通用版本。";
        if(abis.Any(a=>a=="x86"||a=="x86_64"))return "包含 x86 系列原生库，安装前会核对系统架构。";
        return device==null?"需要系统提供 ARM 转译，开机后自动检查。":"已检测到系统 ARM 转译声明，仍需实际启动验证。";
    }
}
sealed partial class Session {
    internal AndroidDevice Device;
}
