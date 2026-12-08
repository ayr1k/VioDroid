param([switch]$WithViolet)
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    python -B scripts/test-frame-dex.py
    if($LASTEXITCODE){throw "Guest frame protocol check failed"}
    .\scripts\build.ps1
    $out=Join-Path $PWD 'dist\VioDroid'
    $trace=Join-Path $PWD '.run\verified.txt'
    if(Test-Path -LiteralPath $trace){
        $requests=Join-Path (Get-Content -LiteralPath $trace -First 1) 'guarded.jsonl'
        if(Test-Path -LiteralPath $requests){
            python -B scripts/test-guards.py $requests "$out\violet.exe"
            if($LASTEXITCODE){throw 'Incompatible VioDroid engine requests'}
        }
    }
    $files=@('VioDroid.exe','violet.exe','THIRD-PARTY.txt','README.md','DEPENDENCIES.md','VALIDATION.md','ROADMAP.md','CONTRACT.md')
    foreach($file in $files){if($file.EndsWith('.md')){Copy-Item -LiteralPath $file -Destination $out}}
    $hashes=foreach($file in $files){(Get-FileHash -LiteralPath (Join-Path $out $file)).Hash.ToLowerInvariant()+'  '+$file}
    [IO.File]::WriteAllLines((Join-Path $out 'SHA256SUMS.txt'),[string[]]$hashes,[Text.Encoding]::ASCII)
    $paths=($files+@('SHA256SUMS.txt')) | ForEach-Object { Join-Path $out $_ }
    Compress-Archive -LiteralPath $paths -DestinationPath 'dist\VioDroid-1.1.8-windows-x64.zip' -Force
    $osFiles=@('dist\VioDroidOSBuilder.exe','os\README.md','os\display.dex','os\guest\boot.sh','src\SystemImage.cs','tools\BuildOS.cs')
    Compress-Archive -LiteralPath $osFiles -DestinationPath 'dist\VioDroid-1.1.8-os.zip' -Force
    $sdk=Join-Path $PWD ('.run\sdk-'+[guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory("$sdk\scripts")
    Copy-Item -LiteralPath integration -Destination "$sdk\integration" -Recurse
    Copy-Item scripts\build-host.ps1,scripts\test-host.ps1 -Destination "$sdk\scripts"
    Copy-Item CONTRACT.md -Destination $sdk
    Compress-Archive -Path "$sdk\*" -DestinationPath 'dist\VioDroid-1.1.8-sdk.zip' -Force
    if($WithViolet){
        .\scripts\build-host.ps1
        $stage=Join-Path $PWD ('.run\combined-'+[guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory("$stage\VioDroid")
        Copy-Item -LiteralPath $paths -Destination "$stage\VioDroid"
        Copy-Item dist\VioletDesktop.exe,vendor\violet.exe,vendor\THIRD-PARTY.txt,README.md -Destination $stage
        [IO.File]::WriteAllText("$stage\portable.flag","")
        $combined=foreach($item in (Get-ChildItem $stage -File -Recurse|Sort-Object FullName)){
            (Get-FileHash -LiteralPath $item.FullName).Hash.ToLowerInvariant()+'  '+$item.FullName.Substring($stage.Length+1).Replace('\','/')
        }
        [IO.File]::WriteAllLines("$stage\SHA256SUMS.txt",[string[]]$combined,[Text.Encoding]::ASCII)
        Compress-Archive -Path "$stage\*" -DestinationPath 'dist\VioDroid-1.1.8-violet-x64.zip' -Force
    }
}finally{Pop-Location}
