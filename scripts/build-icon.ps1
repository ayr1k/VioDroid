# Pack the transparent master into PNG-backed multi-resolution Win32 icon frames.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$assets=(Resolve-Path (Join-Path $PSScriptRoot '..\assets')).Path
$source=[Drawing.Image]::FromFile("$assets\VioDroid.png")
$sizes=16,20,24,32,40,48,64,96,128,256
$frames=@()
try{
    foreach($n in $sizes){
        $bmp=New-Object Drawing.Bitmap($n,$n)
        $g=[Drawing.Graphics]::FromImage($bmp)
        $stream=New-Object IO.MemoryStream
        try {
            $g.InterpolationMode='HighQualityBicubic'
            $g.PixelOffsetMode='HighQuality'
            $g.DrawImage($source,0,0,$n,$n)
            $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
            $frames+=,($stream.ToArray())
            if($n -eq 64){[IO.File]::WriteAllBytes("$assets\VioDroid64.png",$stream.ToArray())}
        }finally{$g.Dispose();$bmp.Dispose();$stream.Dispose()}
    }
    $bw=New-Object IO.BinaryWriter([IO.File]::Create("$assets\VioDroid.ico"))
    try{
        $bw.Write([uint16]0);$bw.Write([uint16]1);$bw.Write([uint16]$sizes.Count)
        $offset=6+16*$sizes.Count
        for($i=0;$i -lt $sizes.Count;$i++){
            $n=$sizes[$i] % 256
            $bw.Write([byte[]]@($n,$n,0,0,1,0,32,0))
            $bw.Write([int]$frames[$i].Length);$bw.Write([int]$offset)
            $offset+=$frames[$i].Length
        }
        foreach($frame in $frames){$bw.Write([byte[]]$frame)}
    }finally{$bw.Dispose()}
}finally{$source.Dispose()}
