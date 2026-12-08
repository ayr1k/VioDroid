param([Parameter(Mandatory)][string]$Iso,[Parameter(Mandatory)][string]$Qemu)
$ErrorActionPreference='Stop'
$sys=(Resolve-Path -LiteralPath $Iso).Path
$exe=(Resolve-Path -LiteralPath $Qemu).Path
Push-Location (Join-Path $PSScriptRoot '..')
try{
    .\scripts\build.ps1 -Tests
    & .\.run\check\Checks.exe --isolated-boot $sys $exe
    if($LASTEXITCODE){throw 'Boot validation failed'}
}finally{Pop-Location}
