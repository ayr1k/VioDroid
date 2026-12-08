param([switch]$Tests,[switch]$ManagedOnly)
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    if (!$ManagedOnly -and (Get-FileHash vendor\violet.exe).Hash -ne 'd7586e175e6fd65674b7b6b74286a5166781338216d8e24a7864905fe4804f6f') {throw 'Unexpected engine build'}
    $fx=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
    $refs=@('WindowsBase','PresentationCore','PresentationFramework') | ForEach-Object {"/r:$fx\WPF\$_.dll"}
    $out=if($ManagedOnly){'.run\managed'}elseif($Tests){'.run\check'}else{'dist\VioDroid'}
    [void][IO.Directory]::CreateDirectory((Join-Path $PWD $out))
    $options=@('/nologo','/platform:x64','/codepage:65001','/optimize+','/unsafe+','/warnaserror+','/win32icon:assets\VioDroid.ico',
     '/resource:os\guest\boot.sh,VioBoot','/resource:os\display.dex,VioDisplay','/resource:assets\VioDroid.png,Brand','/resource:assets\VioDroid.ico,TrayIcon','/r:Microsoft.CSharp.dll','/r:System.IO.Compression.dll','/r:System.Web.Extensions.dll',
     '/r:System.Xaml.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')+$refs
    if($ManagedOnly){$options+=@('/target:exe','/define:CHECKS,MANAGED','/main:Checks',"/out:$out\Checks.exe",'tests\Checks.cs','tests\Display.cs','tests\Multi.cs','tests\Release.cs')}
    elseif($Tests){$options+=@('/target:exe','/define:CHECKS','/main:Checks',"/out:$out\Checks.exe",'tests\*.cs')}
    else{$options+=@('/target:winexe',"/out:$out\VioDroid.exe")}
    & "$fx\csc.exe" @options src\*.cs vendor\*.cs integration\VioContract.cs
    if($LASTEXITCODE){throw 'VioDroid build failed'}
    if($ManagedOnly){return}
    if(!$Tests){
        & "$fx\csc.exe" /nologo /target:exe /platform:x64 /codepage:65001 /optimize+ /warnaserror+ /win32icon:assets\VioDroid.ico /resource:os\guest\boot.sh,VioBoot /resource:os\display.dex,VioDisplay /r:System.IO.Compression.dll /out:dist\VioDroidOSBuilder.exe tools\BuildOS.cs src\SystemImage.cs
        if($LASTEXITCODE){throw 'OS builder failed'}
    }
    Copy-Item vendor\violet.exe,vendor\THIRD-PARTY.txt -Destination $out
}finally{Pop-Location}
