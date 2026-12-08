using System;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;

static class TaskIdentity {
    [StructLayout(LayoutKind.Sequential,Pack=4)]struct PropertyKey {internal Guid Format;internal uint Id;}
    [StructLayout(LayoutKind.Explicit,Size=24)]struct Variant {
        [FieldOffset(0)]internal ushort Type;
        [FieldOffset(8)]internal IntPtr String;
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Properties {
        void GetCount(out uint count);
        void GetAt(uint index,out PropertyKey key);
        void GetValue(ref PropertyKey key,out Variant value);
        void SetValue(ref PropertyKey key,ref Variant value);
        void Commit();
    }
    [DllImport("shell32.dll",PreserveSig=false)]
    static extern void SHGetPropertyStoreForWindow(IntPtr hwnd,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out Properties store);
    internal static string Id(string package){
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(package)))return "Violet.VioDroid."+Bridge.Hash(stream).Substring(0,32);
    }
    internal static void Assign(Window window,string package){
        var key=new PropertyKey{Format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Id=5};
        Guid iid=typeof(Properties).GUID;
        var v=new Variant{Type=31,String=Marshal.StringToCoTaskMemUni(Id(package))};
        Properties props=null;
        try{
            SHGetPropertyStoreForWindow(new WindowInteropHelper(window).Handle,ref iid,out props);
            props.SetValue(ref key,ref v);props.Commit();
        }catch(COMException){}finally{
            Marshal.FreeCoTaskMem(v.String);if(props!=null)Marshal.FinalReleaseComObject(props);
        }
    }
}
