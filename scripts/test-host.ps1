$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $fx=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
    $refs=@('WindowsBase','PresentationCore','PresentationFramework') | ForEach-Object {"/r:$fx\WPF\$_.dll"}
    $temp="$PWD\.run\catalog-$([guid]::NewGuid().ToString('N'))"
    [void][IO.Directory]::CreateDirectory($temp)
    & "$fx\csc.exe" /nologo /platform:x64 /codepage:65001 /warnaserror+ /r:System.Xaml.dll @refs "/out:$temp\Check.exe" integration\HostChecks.cs
    if($LASTEXITCODE){throw 'Host check build failed'}
    & "$temp\Check.exe" "$PWD\dist\VioletDesktop.exe" $temp
    if($LASTEXITCODE){throw 'Host check failed'}
}finally{Pop-Location}
