# CI-safe build/package verification. Never invoke production modules or live desktop tests.
[CmdletBinding()]
param([switch]$PlanOnly)

$ErrorActionPreference='Stop'
function Require([bool]$condition,[string]$message){
    if(!$condition){throw $message}
}
function Invoke-Checked([string]$program,[string[]]$arguments){
    & $program @arguments
    if($LASTEXITCODE -ne 0){throw "$program failed (exit $LASTEXITCODE)"}
}

$repo=Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $repo
try{
    # Workflow is JSON-compatible YAML; validate syntax and key privacy/build contract
    # without third-party parsers or contacting GitHub.
    $workflow=Get-Content -LiteralPath '.github/workflows/build.yml' -Raw | ConvertFrom-Json -AsHashtable
    Require ($workflow.on.Count -eq 1 -and $workflow.on.ContainsKey('workflow_dispatch')) 'Only manual CI is allowed.'
    $retentionInput=$workflow.on.workflow_dispatch.inputs.upload_preview
    Require ($retentionInput.type -eq 'boolean' -and $retentionInput.default -eq $false -and $retentionInput.required -eq $false) 'Private artifact retention must be explicitly opted in.'
    Require ($workflow.permissions.Count -eq 1 -and $workflow.permissions.contents -eq 'read') 'CI token must be contents:read only.'
    Require ($workflow.jobs.Count -eq 1) 'Expected one CI build job.'
    $job=$workflow.jobs.'build-preview'
    Require ($job.'runs-on' -eq 'windows-2025') 'Expected x64 Windows 2025 runner.'
    $actions=@($job.steps | Where-Object { $_.uses })
    Require ($actions.Count -eq 4 -and @($actions | Where-Object {$_.uses -notmatch '^actions/(checkout|setup-dotnet|setup-python|upload-artifact)@[0-9a-f]{40}$'}).Count -eq 0) 'Only full-SHA pinned official actions are permitted.'
    foreach($action in 'checkout','setup-dotnet','setup-python','upload-artifact'){
        Require (@($actions | Where-Object {$_.uses -like "actions/$action@*"}).Count -eq 1) "Expected exactly one $action action."
    }
    $runs=@($job.steps | Where-Object {$_.run})
    Require ($runs.Count -eq 1 -and $runs[0].run -eq './tools/CiPreview15.ps1') 'CI must run the checked local build script only.'
    $checkout=$actions | Where-Object {$_.uses -like 'actions/checkout@*'}
    Require ($checkout.with.'persist-credentials' -eq $false) 'Checkout must not persist credentials.'
    $upload=$actions | Where-Object {$_.uses -like 'actions/upload-artifact@*'}
    Require ($upload.if -eq '${{ success() && inputs.upload_preview && github.event.repository.private }}') 'Artifact must follow successful checks and require explicit private upload.'

    $solution='GlassKit.slnx'
    $checks='tests/GlassKit.Checks/GlassKit.Checks.csproj'
    $audio='tests/Audio03/GlassKit.AudioChecks.csproj'
    $capture='tests/GlassKit.CaptureChecks/GlassKit.CaptureChecks.csproj'
    $telemetry='tests/GlassKit.TelemetryChecks/GlassKit.TelemetryChecks.csproj'
    $offers='tests/GlassKit.HubOfferChecks/GlassKit.HubOfferChecks.csproj'
    foreach($path in $solution,$checks,$audio,$capture,$telemetry,$offers,'tools/Pack09.ps1','tools/ReviewUx.ps1','tools/TestAcceptancePlans.ps1','tools/VerifyPortable.py','tests/GlassKit.Checks/NativeRuntime.ps1','tests/GlassKit.Checks/OwnedIcons.ps1','LICENSE','THIRD_PARTY_NOTICES.md','README.md','docs/stages/cc/runtime-license.txt','docs/stages/PREVIEW15_START.md','docs/USER_GUIDE_RU.md','docs/USER_GUIDE_EN.md','docs/WINDOWS_SDK_REDISTRIBUTION.md'){
        Require (Test-Path -LiteralPath $path -PathType Leaf) "Missing CI input: $path"
    }
    $hubVersion=([xml](Get-Content -LiteralPath 'src/GlassKit.Hub/GlassKit.Hub.csproj' -Raw)).Project.PropertyGroup.Version
    Require ($hubVersion -eq '0.9.15') 'This CI plan is pinned to Preview15. Update package version and workflow together.'
    $zipRelative='artifacts/public-preview15-acceptance/GlassKit-0.9.15-preview-win-x64-public.zip'
    $pack=./tools/Pack09.ps1 -PublicPreview15 -PlanOnly
    $review=./tools/ReviewUx.ps1 -PublicPreview15 -PlanOnly
    Require ($pack.Root -eq $review.Root -and $pack.Zip -eq $review.Zip -and $pack.Zip -eq (Join-Path $repo $zipRelative)) 'Public preview package/review path mismatch.'
    Require ($pack.PublicGuidesOnly -and $pack.StartGuide -eq 'docs/stages/PREVIEW15_START.md' -and ($pack.Modules -join ',') -eq 'Audio,Dock,Hub,ControlCenter,Clipboard,Look,Workspace,Drop') 'Public preview must include only the public guide and all eight modules.'
    Require ($review.RequireVersionLabels -and ($review.ExtraChecks -join ',') -eq 'NativeRuntime,OwnedIcons,WeatherAttribution') 'Public review plan must retain the additional release checks.'
    # Verify the archive guide contract without requiring any private historical guide files.
    Invoke-Checked 'python' @('-B','-c','from tools.VerifyPortable import contract; m,g=contract("GlassKit-0.9.15-preview-win-x64-public.zip"); assert len(m)==8 and g==[("START.md","PREVIEW15_START.md")]; print("PASS public-only archive guide contract")')
    $artifactPaths=@($upload.with.path -split '\r?\n')
    Require ($artifactPaths.Count -eq 3 -and $artifactPaths -contains $zipRelative -and $artifactPaths -contains "$zipRelative.sha256" -and $artifactPaths -contains 'artifacts/public-preview15-acceptance/CI-STATUS.md') 'Unexpected artifact file allowlist.'
    ./tools/TestAcceptancePlans.ps1
    if($PlanOnly){
        'PASS CI document, manual/private-only gates, all public source paths and PublicPreview15 dry-run contracts.'
        'PLAN ONLY: no SDK installation, build, package, live checks or artifact uploaded.'
        return
    }

    Require ($IsWindows -and [Environment]::Is64BitProcess) 'Use an x64 Windows PowerShell 7 process.'
    Require (!(Test-Path -LiteralPath $pack.Root)) 'Use a fresh checkout, never overwrite a previous public preview root.'
    $tracked=(& git status --porcelain --untracked-files=no)
    Require ($LASTEXITCODE -eq 0 -and !$tracked) 'Use a clean committed source checkout.'
    $env:DOTNET_CLI_UI_LANGUAGE='en-US'
    $version=(& dotnet --version)
    Require ($LASTEXITCODE -eq 0 -and $version -match '^10\.0\.[0-9]+$') 'Expected .NET 10 stable SDK selected via global.json.'
    $info=(& dotnet --info)
    Require ($LASTEXITCODE -eq 0 -and (($info -join "`n") -match '(?im)^\s*Architecture:\s*x64\s*$')) 'Expected x64 .NET host.'
    $runtimes=(& dotnet --list-runtimes)
    Require ($LASTEXITCODE -eq 0 -and [bool]($runtimes | Where-Object {$_ -match '^Microsoft\.WindowsDesktop\.App 10\.'})) 'Missing .NET Desktop Runtime 10; check SDK installation.'
    Invoke-Checked 'python' @('-B','-c','import struct,sys; assert struct.calcsize("P")==8 and sys.version_info[:2]==(3,12)')
    $vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    Require (Test-Path -LiteralPath $vswhere -PathType Leaf) 'vswhere missing.'
    $vs=(& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
    Require ($LASTEXITCODE -eq 0 -and [bool]$vs -and (Test-Path -LiteralPath (Join-Path $vs 'Common7/Tools/Microsoft.VisualStudio.DevShell.dll') -PathType Leaf)) 'Missing Visual Studio x64 C++ tools / DevShell.'
    $includes=Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/Include'
    Require (Test-Path -LiteralPath $includes -PathType Container) 'Windows SDK include root missing.'
    $winrt=@(Get-ChildItem -LiteralPath $includes -Directory | Where-Object {Test-Path -LiteralPath (Join-Path $_.FullName 'cppwinrt/winrt/Windows.UI.Composition.h') -PathType Leaf})
    Require ($winrt.Count -gt 0) 'Windows SDK C++/WinRT headers missing.'
    $toolset=(Get-Content -LiteralPath (Join-Path $vs 'VC/Auxiliary/Build/Microsoft.VCToolsVersion.default.txt') -Raw).Trim()
    $compiler=(Get-Item -LiteralPath (Join-Path $vs "VC/Tools/MSVC/$toolset/bin/Hostx64/x64/cl.exe")).VersionInfo.ProductVersion
    Require ($compiler -match '^14\.\d+\.\d+\.\d+$') 'Unexpected MSVC toolset version.'
    $vc=Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64' -ErrorAction SilentlyContinue
    Require ($null -ne $vc -and $vc.Installed -eq 1 -and $vc.Version -match '^v?14\.\d+\.\d+\.\d+$') 'Install the supported separate Visual C++ v14 Redistributable (x64) before building the public preview.'
    Require ([version]($vc.Version.TrimStart('v')) -ge [version]$compiler) 'Installed x64 Visual C++ runtime must be at least the selected MSVC compiler version.'
    Write-Output "SDK $version; C++ tools, WinRT headers and separate retail runtime $($vc.Version) found (compiler $compiler)."

    Invoke-Checked 'dotnet' @('build',$solution,'-c','Release','-warnaserror')
    # Core is pure JSON/geometry plus an offscreen WPF TextBlock bitmap. No desktop HWND or DWM.
    Invoke-Checked 'dotnet' @('run','--project',$checks,'-c','Release','--no-build')
    # Explicit quick-controls flag exits before the real audio engine or playback.
    Invoke-Checked 'dotnet' @('run','--project',$audio,'-c','Release','--no-build','--','--quick-controls')
    foreach($project in $capture,$telemetry,$offers){
        Invoke-Checked 'dotnet' @('build',$project,'-c','Release','-warnaserror')
    }
    foreach($project in $capture,$telemetry){
        Invoke-Checked 'dotnet' @('run','--project',$project,'-c','Release','--no-build')
    }

    # Pack from the exact freshly compiled solution. Verify every portable payload
    # against this source/build, guides, notices and trusted embedded module manifests.
    # Offscreen, deterministic PNG/ICO generation is a source-only check.
    $iconChecks=(& powershell.exe -NoProfile -STA -File ./tests/GlassKit.Checks/OwnedIcons.ps1)
    Require ($LASTEXITCODE -eq 0 -and @($iconChecks | Where-Object {$_ -match '^PASS '}).Count -eq 22) 'OwnedIcons source fixture failed.'
    $iconChecks | Write-Output

    ./tools/Pack09.ps1 -PublicPreview15
    Invoke-Checked 'python' @('-B','tools/VerifyPortable.py',$pack.Zip)
    # Inspect PE import tables, not a loaded module or the live desktop.
    $nativeChecks=(& ./tests/GlassKit.Checks/NativeRuntime.ps1 -NativePath @((Join-Path $pack.Bundle 'Audio/GlassKit.Rendering.Native.dll'),(Join-Path $pack.Bundle 'Dock/GlassKit.Rendering.Native.dll')))
    Require (@($nativeChecks | Where-Object {$_ -match '^PASS Release native imports external retail CRT:'}).Count -eq 2) 'Both public native DLLs must import separate retail CRT.'
    $nativeChecks | Write-Output
    $identity=Get-Content -LiteralPath (Join-Path $pack.Bundle 'BUILD_INFO.json') -Raw | ConvertFrom-Json
    Require ($identity.MinimumVcRuntime -eq $compiler -and $identity.VcRedistributableBundled -eq $false) 'Public build runtime identity mismatch.'
    $packages=Join-Path $pack.Bundle 'Packages'
    $trust=Join-Path $pack.Bundle 'Hub/trusted.txt'
    Invoke-Checked 'dotnet' @('run','--project',$offers,'-c','Release','--no-build','--',$packages,$trust)

    $name=[IO.Path]::GetFileName($pack.Zip)
    $hash=(Get-FileHash -LiteralPath $pack.Zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "$($pack.Zip).sha256" -Value "$hash  $name" -Encoding ASCII
    $revision=(& git rev-parse HEAD)
    if($LASTEXITCODE){throw 'Cannot determine source revision.'}
    $status=@(
        '# CI-only unsigned public-format preview (0.9.15)'
        ''
        "Source revision: $revision"
        ".NET SDK: $version; MSVC: $compiler; installed VC runtime: $($vc.Version); runner image: $env:ImageOS $env:ImageVersion"
        "ZIP SHA-256: $hash"
        ''
        'PASS: packaging/review plan contracts, Release build, Core + offscreen WPF text, Audio QuickControls, Capture routing, synthetic PDH buffer, trusted Hub package validation, OwnedIcons, NativeRuntime, Pack09 PublicPreview15 and strict VerifyPortable (public-only guides, BUILD_INFO, no bundled CRT).'
        ''
        'NOT TESTED: full ReviewUx, visual weather attribution fixtures, native DWM/composition pixels, live mouse/focus, real devices, real notifications, actual clipboard, Explorer taskbar recovery, multi-display/fullscreen, installer, and repeat-click minimization on physical desktop.'
        ''
        'CI does not publish a release or install the application. This artifact is not a public release or live acceptance; it requires separate approval before redistribution.'
    )
    Set-Content -LiteralPath (Join-Path $pack.Root 'CI-STATUS.md') -Value $status -Encoding utf8NoBOM
    if($env:GITHUB_STEP_SUMMARY){Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $status -Encoding utf8NoBOM}
    Write-Output 'PASS CI-safe PublicPreview15 package verification; NOT TESTED live desktop acceptance.'
}finally{
    Pop-Location
}
