param([Parameter(Mandatory)][string[]]$NativePath)
$ErrorActionPreference='Stop'
$vs=& "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$vs){throw 'MSVC installation not found.'}
$toolset=(Get-Content (Join-Path $vs 'VC/Auxiliary/Build/Microsoft.VCToolsVersion.default.txt') -Raw).Trim()
$dump=Join-Path $vs "VC/Tools/MSVC/$toolset/bin/Hostx64/x64/dumpbin.exe"
if(!(Test-Path -LiteralPath $dump -PathType Leaf)){throw 'MSVC dumpbin not found.'}
foreach($path in $NativePath){
    $resolved=(Resolve-Path -LiteralPath $path).Path
    $lines=& $dump /dependents $resolved
    if($LASTEXITCODE){throw 'dumpbin dependency check failed.'}
    $deps=@($lines | ForEach-Object { if($_ -match '^\s+([A-Za-z0-9._-]+\.dll)\s*$') {$Matches[1].ToLowerInvariant()} })
    if(!($deps -contains 'vcruntime140.dll')){throw 'Release native must import the separately installed MSVC runtime, not statically embed it.'}
    if($deps -match '^(msvcp\d+d|vcruntime\d+d|vcruntime\d+_\d+d|ucrtbased)\.dll$'){throw 'Debug CRT imports forbidden in portable Release.'}
    Write-Output ("PASS Release native imports external retail CRT: " + (Split-Path $resolved -Leaf) + "; " + (($deps | Where-Object {$_ -match '^(msvcp|vcruntime|api-ms-win-crt|ucrt)'}) -join ', '))
}
