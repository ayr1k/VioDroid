param([string]$Violet=(Join-Path $PSScriptRoot '..\..\Violet'),[ValidatePattern('^[0-9a-f]{40}$')][string]$Revision='022aef3dc4103ed543ebf3bf43215c5e11080b6a')
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try{
    $stage=Join-Path $PWD ('.run\host-'+[guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory("$stage\target\release")
    $pin=$Revision
    git -C $Violet archive --format=zip -o "$stage\input.zip" $pin desktop scripts/build.ps1 src/catalog.json
    if($LASTEXITCODE){throw 'Violet base commit missing'}
    Expand-Archive -LiteralPath "$stage\input.zip" -DestinationPath $stage
    $file="$stage\desktop\Shell.cs"
    $s=[IO.File]::ReadAllText($file)
    $nav='nav.Children.Add(NavButton("'+[char]0x5E94+[char]0x7528+'","\uE71D",6));'
    if($s.Contains('VioPage(') -or $s.Contains('p==11?') -or !$s.Contains($nav) -or !$s.Contains('p==10?MultiPage():Settings()')){throw 'Unexpected shell version'}
    $s=$s.Replace($nav,$nav+'nav.Children.Add(NavButton("VioDroid","\uE8EA",11));').Replace('p==10?MultiPage():Settings()','p==10?MultiPage():p==11?VioPage():Settings()')
    [IO.File]::WriteAllText($file,$s)
    Copy-Item integration\VioDroidPage.cs,integration\VioContract.cs -Destination "$stage\desktop"
    & "$stage\scripts\build.ps1" -DesktopOnly
    [void][IO.Directory]::CreateDirectory("$PWD\dist")
    Copy-Item "$stage\target\release\VioletDesktop.exe" -Destination dist
    Write-Output "Violet desktop integration compiled from $pin"
}finally{Pop-Location}
