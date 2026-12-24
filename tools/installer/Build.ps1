[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PortableZip,
    [Parameter(Mandatory)][string]$ExpectedSha256,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.9.15',
    [Parameter(Mandatory)][string]$VcMinimum,
    [switch]$ReviewedPreview,
    [string]$Compiler = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Inno Setup 7\ISCC.exe')
)
$ErrorActionPreference = 'Stop'
if(!$ReviewedPreview){throw 'Use -ReviewedPreview only after approving the exact public preview ZIP.'}
if($ExpectedSha256 -notmatch '^[0-9a-fA-F]{64}$'){throw 'Supply a complete reviewed archive SHA256.'}
if($VcMinimum -notmatch '^14\.\d+\.\d+\.\d+$' -or [version]$VcMinimum -lt [version]'14.51.36256.0'){throw 'Supply the exact x64 VC runtime minimum for the reviewed MSVC toolset.'}
if([IO.Path]::GetFileName($PortableZip) -ne "GlassKit-$Version-preview-win-x64-public.zip"){throw 'Supply the separately reviewed public preview archive (expected -public.zip basename).'}
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$archive = (Resolve-Path -LiteralPath $PortableZip).Path
if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $ExpectedSha256){throw 'ZIP SHA256 mismatch; cannot package.'}
$Compiler=(Resolve-Path -LiteralPath $Compiler).Path
$signature=Get-AuthenticodeSignature -LiteralPath $Compiler
if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Pyrsys B\.V\.'){throw 'Only a valid official Pyrsys B.V. signed Inno Setup compiler is accepted.'}
$buildRoot = Join-Path $repo 'artifacts\installer-preview'
New-Item -ItemType Directory -Path $buildRoot -Force | Out-Null
$out = Join-Path $buildRoot ('Setup-'+$Version+'-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out | Out-Null
$payload = Join-Path $out 'Payload'
New-Item -ItemType Directory -Path $payload | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z=[IO.Compression.ZipFile]::OpenRead($archive)
try {
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $records=@()
    foreach($entry in $z.Entries){
        $name=$entry.FullName
        if([string]::IsNullOrWhiteSpace($name) -or $name.Contains('\') -or $name.Contains(':') -or $name.StartsWith('/') -or $name.Contains('//')){throw 'Unsafe archive entry.'}
        $relative=$name.TrimEnd('/'); if($relative.Split('/') | Where-Object {$_ -in '.', '..' -or [string]::IsNullOrWhiteSpace($_)}){throw 'Unsafe archive traversal.'}
        if(!$seen.Add($relative)){throw 'Duplicate archive entry (case insensitive).'}
        $dest=[IO.Path]::GetFullPath((Join-Path $payload $relative))
        if(!$dest.StartsWith($payload+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Archive file outside payload.'}
        if($name.EndsWith('/')){New-Item -ItemType Directory -Path $dest -Force|Out-Null;continue}
        New-Item -ItemType Directory -Path (Split-Path -Parent $dest) -Force|Out-Null
        $stream=$entry.Open();$sha=[Security.Cryptography.SHA256]::Create()
        try{$expected=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}finally{$sha.Dispose();$stream.Dispose()}
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dest,$false)
        $actual=(Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash
        if($actual -ne $expected -or (Get-Item -LiteralPath $dest).Length -ne $entry.Length){throw "Extracted byte mismatch: $relative"}
        $records += [ordered]@{Path=$relative;Length=$entry.Length;SHA256=$actual}
    }
    if($records.Count -eq 0){throw 'Empty public preview payload.'}
    $entryCount=$z.Entries.Count
}finally{$z.Dispose()}
$ids=@('Hub','Dock','Audio','ControlCenter','Clipboard','Drop','Look','Workspace')
$hashes=[ordered]@{}
foreach($id in $ids){
    $exe=Join-Path $payload "$id\GlassKit.$id.exe"
    foreach($extension in 'exe','dll','deps.json','runtimeconfig.json'){if(!(Test-Path -LiteralPath (Join-Path $payload "$id\GlassKit.$id.$extension") -PathType Leaf)){throw "Missing $id/$extension"}}
    $hashes[$id]=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
}
$v=(Get-Item -LiteralPath (Join-Path $payload 'Hub\GlassKit.Hub.exe')).VersionInfo
if("$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)" -ne $Version){throw 'Hub version does not match installer.'}
foreach($entry in 'LICENSE','THIRD_PARTY_NOTICES.md','docs\USER_GUIDE_EN.md','docs\USER_GUIDE_RU.md','docs\WINDOWS_SDK_REDISTRIBUTION.md'){if(!(Test-Path -LiteralPath (Join-Path $payload $entry) -PathType Leaf)){throw "Missing $entry"}}
$marker=Join-Path $payload 'installer-owner-v1.json'
if(Test-Path -LiteralPath $marker){throw 'Unexpected pre-existing owner marker.'}
[IO.File]::WriteAllText($marker,([ordered]@{Schema=1;AppId='{4FCA6E5B-1BA2-4798-99F1-C0BC46269056}';Version=$Version;PackageSha256=$ExpectedSha256.ToUpperInvariant();Executables=$hashes}|ConvertTo-Json -Depth 4),[Text.UTF8Encoding]::new($false))
$helper=Join-Path $out 'GlassKit.Lifecycle.exe';$tests=Join-Path $out 'LifecycleTests.exe'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source=Join-Path $PSScriptRoot 'Lifecycle.cs';$testSource=Join-Path $PSScriptRoot 'LifecycleTests.cs'
& $csc /nologo /target:exe /platform:x64 /optimize+ /warnaserror+ /r:System.Web.Extensions.dll "/out:$helper" $source
if($LASTEXITCODE){throw 'Guard compile failed.'}
& $csc /nologo /target:exe /platform:x64 /optimize+ /warnaserror+ /r:System.Web.Extensions.dll /main:LifecycleTests "/out:$tests" $source $testSource
if($LASTEXITCODE){throw 'Guard review compile failed.'}
& $tests (Join-Path $out 'HelperFixture') | Tee-Object -FilePath (Join-Path $out 'LifecycleChecks.txt')
if($LASTEXITCODE){throw 'Guard review failed.'}
# Setup compile only. This command never starts the resulting Setup.exe.
$label='reviewed preview candidate'
& $Compiler /Qp "/DAppVersion=$Version" "/DPackageSha256=$ExpectedSha256" "/DPayloadDir=$payload" "/DHelperExe=$helper" "/DOutputDir=$out" "/DVcMinimum=$VcMinimum" "/DPreviewLabel=$label" (Join-Path $PSScriptRoot 'GlassKit.iss') 2>&1 | Tee-Object -FilePath (Join-Path $out 'InnoCompile.txt')
if($LASTEXITCODE){throw 'Inno compile failed.'}
$setup=Join-Path $out "GlassKit-$Version-preview-Setup.exe"
if(!(Test-Path -LiteralPath $setup -PathType Leaf)){throw 'Expected installer missing.'}
$receipt=[ordered]@{Version=$Version;PreviewLabel=$label;PortableArchiveSha256=$ExpectedSha256;ArchiveEntries=$entryCount;ExtractedFiles=$records.Count;PayloadFiles=$records;OwnerMarkerSha256=(Get-FileHash -LiteralPath $marker).Hash;LifecycleSha256=(Get-FileHash -LiteralPath $helper).Hash;CompilerSha256=(Get-FileHash -LiteralPath $Compiler).Hash;CompilerSigner=$signature.SignerCertificate.Subject;VcMinimum=$VcMinimum;SetupSize=(Get-Item -LiteralPath $setup).Length;SetupSha256=(Get-FileHash -LiteralPath $setup).Hash;SetupSignature=(Get-AuthenticodeSignature -LiteralPath $setup).Status.ToString();CleanInstallUpgradeUninstall='NOT TESTED';SetupLaunched=$false}
$receipt|ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'InstallerReceipt.json') -Encoding utf8
"Setup: $setup";"SHA256: $($receipt.SetupSha256)";"Byte-identical payload files: $($records.Count), archive entries: $entryCount";"Clean-machine lifecycle: NOT TESTED; no install or live changes."
