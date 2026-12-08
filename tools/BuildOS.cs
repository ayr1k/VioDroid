using System;
using System.IO;
using System.Reflection;

[assembly: AssemblyVersion("1.0.0.0")]
static class BuildOS {
    static int Main(string[] args){
        try{
            if(args.Length!=2){
                Console.Error.WriteLine("Usage: VioDroidOSBuilder.exe <Bliss-16.9.7.iso> <VioDroidOS-1.0-Bliss-v16.9.7.iso>");
                return 2;
            }
            var output=Path.GetFullPath(args[1]);
            if(!output.EndsWith(".iso",StringComparison.OrdinalIgnoreCase)||File.Exists(output))
                throw new IOException("Choose a new .iso file. Existing files will not be overwritten.");
            SystemImage.Publish(Path.GetFullPath(args[0]),output,true);
            using(var iso=File.OpenRead(output)){
                var sha=SystemImage.Hash(iso);
                if(sha!=SystemImage.ImageHash)throw new InvalidDataException("Unexpected output hash: "+sha);
                Console.WriteLine(SystemImage.Release+" SHA-256 "+sha);
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}
