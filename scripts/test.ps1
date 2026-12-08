param([string]$Samples,[string]$Legacy,[switch]$ManagedOnly)
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try{
    .\scripts\build.ps1 -Tests -ManagedOnly:$ManagedOnly
    $out=Join-Path $pwd.Path ('.run\qa-'+[guid]::NewGuid().ToString('N'))
    python -B scripts/test-frame-dex.py --fixtures "$out\wire"
    if($LASTEXITCODE){throw 'Guest packet generation failed'}
    $options=@($out)
    if($Samples){$options+=@((Resolve-Path $Samples).Path)}
    if($Legacy){if(!$Samples){throw "Legacy requires Samples"};$options+=@((Resolve-Path $Legacy).Path)}
    if($ManagedOnly){& .\.run\managed\Checks.exe @options}
    else{& .\.run\check\Checks.exe @options}
    if($LASTEXITCODE){throw 'Checks failed'}
    Set-Content .run\verified.txt -Value $out -Encoding ASCII
}finally{Pop-Location}
