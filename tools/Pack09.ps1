# Run from the repository root after the incremental Release build.
[CmdletBinding()]
param([switch]$DesignPreview,[switch]$Pult,[switch]$Shelf,[switch]$Look,[switch]$Workspace,[switch]$Optics,[switch]$Ux,[switch]$DockInteraction,[switch]$Polish,[switch]$Drop,[switch]$MacShell,[switch]$Features,[switch]$EdgeLine,[switch]$UxHotfix,[switch]$Preview15,[switch]$PublicPreview15,[switch]$PlanOnly)
if(([int]$Pult.IsPresent + [int]$DesignPreview.IsPresent + [int]$Shelf.IsPresent + [int]$Look.IsPresent + [int]$Workspace.IsPresent + [int]$Optics.IsPresent + [int]$Ux.IsPresent + [int]$DockInteraction.IsPresent + [int]$Polish.IsPresent + [int]$Drop.IsPresent + [int]$MacShell.IsPresent + [int]$Features.IsPresent + [int]$EdgeLine.IsPresent + [int]$UxHotfix.IsPresent + [int]$Preview15.IsPresent + [int]$PublicPreview15.IsPresent) -gt 1){throw 'Select one acceptance package.'}
$ErrorActionPreference='Stop'
if($PublicPreview15){$Preview15=$true}
if($Preview15){$UxHotfix=$true}
if($UxHotfix){$EdgeLine=$true}
if($EdgeLine){$Features=$true}
if($Features){$MacShell=$true}
if($MacShell){$Drop=$true}
if($Drop){$Polish=$true}
if($Polish){$DockInteraction=$true}
if($DockInteraction){$Ux=$true} # Interaction extends the complete UX bundle.
if($Ux){$Optics=$true} # UX extends the complete optics bundle.
$root=Join-Path $PWD $(if($PublicPreview15){'artifacts/public-preview15-acceptance'}elseif($Preview15){'artifacts/preview15-acceptance'}elseif($UxHotfix){'artifacts/ux-hotfix-acceptance'}elseif($EdgeLine){'artifacts/edge-line-acceptance'}elseif($Features){'artifacts/features-acceptance'}elseif($MacShell){'artifacts/mac-shell-acceptance'}elseif($Drop){'artifacts/drop-acceptance'}elseif($Polish){'artifacts/polish-acceptance'}elseif($DockInteraction){'artifacts/dock-interaction-acceptance'}elseif($Ux){'artifacts/ux-acceptance'}elseif($Optics){'artifacts/optics-acceptance'}elseif($Workspace){'artifacts/workspace-acceptance'}elseif($Look){'artifacts/look-acceptance'}elseif($Shelf){'artifacts/shelf-acceptance'}elseif($Pult){'artifacts/pult-acceptance'}elseif($DesignPreview){'artifacts/design-acceptance'}else{'artifacts/09'})
$bundle=Join-Path $root $(if($PublicPreview15){'GlassKit-0.9.15-preview-win-x64-public'}elseif($Preview15){'GlassKit-0.9.15-preview-win-x64'}elseif($UxHotfix){'GlassKit-0.9.14-ux-hotfix-win-x64'}elseif($EdgeLine){'GlassKit-0.9.13-edge-line-win-x64'}elseif($Features){'GlassKit-0.9.12-features-win-x64'}elseif($MacShell){'GlassKit-0.9.11-mac-shell-win-x64'}elseif($Drop){'GlassKit-0.9.10-drop-win-x64'}elseif($Polish){'GlassKit-0.9.9-polish-win-x64'}elseif($DockInteraction){'GlassKit-0.9.8-dock-interaction-win-x64'}elseif($Ux){'GlassKit-0.9.7-ux-win-x64'}elseif($Optics){'GlassKit-0.9.6-pearl-twilight-win-x64'}elseif($Workspace){'GlassKit-0.9.5-workspace-win-x64'}elseif($Look){'GlassKit-0.9.4-look-win-x64'}elseif($Shelf){'GlassKit-0.9.3-shelf-win-x64'}elseif($Pult){'GlassKit-0.9.2-pult-win-x64'}elseif($DesignPreview){'GlassKit-0.9.1-three-materials-win-x64'}else{'GlassKit-0.9.0-win-x64-autohide'})
$guide=if($Preview15){'docs/stages/PREVIEW15_START.md'}elseif($UxHotfix){'docs/stages/UX_HOTFIX_START.md'}elseif($EdgeLine){'docs/stages/UX_PATCH_START.md'}elseif($Features){'docs/stages/FEATURES_START.md'}elseif($MacShell){'docs/stages/MAC_SHELL_START.md'}elseif($Drop){'docs/stages/DROP_START.md'}elseif($Polish){'docs/stages/POLISH_START.md'}elseif($DockInteraction){'docs/stages/DOCK_INTERACTION_START.md'}elseif($Ux){'docs/stages/UX_START.md'}elseif($Optics){'docs/stages/OPTICS_START.md'}elseif($Workspace){'docs/stages/WORKSPACE_START.md'}elseif($Look){'docs/stages/LOOK_START.md'}elseif($Shelf){'docs/stages/SHELF_START.md'}elseif($Pult){'docs/stages/PULT_START.md'}elseif($DesignPreview){'docs/stages/DESIGN_MATERIALS_START.md'}else{'docs/stages/GLASS_09_START.md'}
$modules=@('Audio','Dock','Hub','ControlCenter')
if($Shelf -or $Look -or $Workspace -or $Optics){$modules+='Clipboard'}
if($Look -or $Workspace -or $Optics){$modules+='Look'}
if($Workspace -or $Optics){$modules+='Workspace'}
if($Drop){$modules+='Drop'}
if($PlanOnly){[pscustomobject]@{Root=$root;Bundle=$bundle;Zip=($bundle+'.zip');StartGuide=$guide;Modules=$modules;PublicGuidesOnly=$PublicPreview15.IsPresent};return}
if($PublicPreview15){
    # Record only source and tool versions, never a local build path or author identity.
    $sourceCommit=(& git rev-parse HEAD)
    if($LASTEXITCODE -ne 0 -or $sourceCommit -notmatch '^[0-9a-f]{40}$'){throw 'PublicPreview15 requires the exact source Git revision.'}
    $dirty=(& git status --porcelain --untracked-files=no)
    if($LASTEXITCODE -ne 0 -or $dirty){throw 'PublicPreview15 requires a clean tracked source tree.'}
    $sdk=(& dotnet --version)
    if($LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.0\.\d+$'){throw 'Expected stable .NET 10 SDK.'}
    $vs=& "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if(!$vs){throw 'MSVC installation not found.'}
    $toolset=(Get-Content (Join-Path $vs 'VC/Auxiliary/Build/Microsoft.VCToolsVersion.default.txt') -Raw).Trim()
    $cl=Join-Path $vs "VC/Tools/MSVC/$toolset/bin/Hostx64/x64/cl.exe"
    $compiler=(Get-Item -LiteralPath $cl).VersionInfo.ProductVersion
    if($compiler -notmatch '^14\.\d+\.\d+\.\d+$'){throw 'Unexpected MSVC toolset version.'}
    $publicBuild=[ordered]@{Version='0.9.15-preview';Architecture='x64';SourceCommit=$sourceCommit;DotnetSdk=$sdk;MsvcToolset=$compiler;MinimumVcRuntime=$compiler;VcRedistributableBundled=$false}
}
# Do not overwrite any MacShell, Features or EdgeLine bundles, manifests, ZIPs, or previous review runs.
if($MacShell){
    if(!(Test-Path -LiteralPath 'GlassKit.slnx' -PathType Leaf)){throw 'Use the GlassKit checkout.'}
    if(!(Test-Path -LiteralPath $guide -PathType Leaf)){throw 'MacShell acceptance guide is missing.'}
    if(Test-Path -LiteralPath $root){
        if($PublicPreview15){throw 'Choose a fresh PublicPreview15 root; existing archive and evidence are untouched.'}
        if($Preview15){throw 'Choose a fresh Preview15 acceptance root; existing archive and evidence are untouched.'}
        if($UxHotfix){throw 'Choose a fresh UxHotfix acceptance root; existing archive and evidence are untouched.'}
        if($EdgeLine){throw 'Choose a fresh EdgeLine acceptance root; existing archive and evidence are untouched.'}
        if($Features){throw 'Choose a fresh Features acceptance root; existing archive and evidence are untouched.'}
        throw 'Choose a fresh MacShell acceptance root; existing archive and evidence are untouched.'
    }
    if($Features){
        if(!$PublicPreview15 -and !(Test-Path -LiteralPath 'docs/stages/MAC_SHELL_START.md' -PathType Leaf)){throw 'Prior MacShell acceptance guide is missing.'}
        if(!$PublicPreview15 -and $EdgeLine -and !(Test-Path -LiteralPath 'docs/stages/FEATURES_START.md' -PathType Leaf)){throw 'Prior Features acceptance guide is missing.'}
        $hub=Get-Item -LiteralPath 'src/GlassKit.Hub/bin/Release/net10.0-windows/GlassKit.Hub.exe'
        $v=$hub.VersionInfo
        $version="$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)"
        if($Preview15 -and $version -ne '0.9.15'){throw 'Preview15 requires a fresh 0.9.15 Release Hub; build this checkout first.'}
        if(!$Preview15 -and $UxHotfix -and $version -ne '0.9.14'){throw 'UxHotfix requires a fresh 0.9.14 Release Hub; build this checkout first.'}
        if(!$UxHotfix -and $EdgeLine -and $version -ne '0.9.13'){throw 'EdgeLine requires a fresh 0.9.13 Release Hub; build this checkout first.'}
        if(!$EdgeLine -and $version -ne '0.9.12'){throw 'Features requires a fresh 0.9.12 Release Hub; build this checkout first.'}
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $root) -Force | Out-Null
    # Claim the new root without -Force, including against a concurrent packager.
    New-Item -ItemType Directory -Path $root | Out-Null
}
if(($Look -or $Workspace -or $Optics) -and (Test-Path -LiteralPath $bundle)){throw 'Choose a clean acceptance bundle directory.'}
$packages=Join-Path $bundle 'Packages'
New-Item -ItemType Directory -Force $packages | Out-Null
$trusted=@()
foreach($id in 'Audio','Dock','Hub'){
    $name="GlassKit.$id"
    $source=Join-Path $PWD "src/$name/bin/Release/net10.0-windows"
    if($id -eq 'Dock'){$source+='10.0.22621.0'}
    $target=Join-Path $bundle $id
    New-Item -ItemType Directory -Force $target | Out-Null
    $files=Get-ChildItem $source -File | Where-Object Extension -In '.dll','.json','.exe'
    $files | Copy-Item -Destination $target
    if($id -eq 'Hub'){continue}
    $files=$files | ForEach-Object {Get-Item (Join-Path $target $_.Name)}
    $hashes=[ordered]@{}
    foreach($file in $files){$hashes[$file.Name]=(Get-FileHash $file.FullName -Algorithm SHA256).Hash}
    $v=(Get-Item "$target/$name.exe").VersionInfo
    $version="$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)"
    $versions=@($version)

    foreach($revision in $versions){
        $output=if($revision -eq $version){$packages}else{$root}
        $manifest=[ordered]@{Id=$id;Version=$revision;Architecture='x64';MinimumHub=$(if($id -eq 'Dock'){'0.5.2'}else{'0.5.1'});Entry="$name.exe";Runtime='Microsoft.WindowsDesktop.App 10.0';Files=$hashes}
        $header=Join-Path $root 'manifest.json'
        [IO.File]::WriteAllText($header,($manifest | ConvertTo-Json -Depth 4),[Text.UTF8Encoding]::new($false))
        $trusted+=(Get-FileHash $header -Algorithm SHA256).Hash
        Compress-Archive -LiteralPath (@($files.FullName)+$header) -DestinationPath "$output/$name-$revision.zip" -Force
    }
}
$trusted | Set-Content "$bundle/Hub/trusted.txt" -Encoding ASCII
if(!$Pult -and !$Shelf -and !$Look -and !$Workspace -and !$Optics){$trusted | Set-Content "$source/trusted.txt" -Encoding ASCII}
$center=Join-Path $bundle 'ControlCenter'
New-Item -ItemType Directory -Force $center | Out-Null
$bin="src/GlassKit.ControlCenter/bin/Release/net10.0-windows10.0.22621.0"
Get-ChildItem $bin -File | Where-Object Extension -In '.dll','.json','.exe' | Copy-Item -Destination $center
if(Test-Path "$bin/runtimes"){Copy-Item "$bin/runtimes" -Recurse -Destination $center -Force}
function Copy-StandaloneModule([string]$id){
    $name="GlassKit.$id"
    $project=Join-Path $PWD "src/$name"
    $framework=([xml](Get-Content -LiteralPath (Join-Path $project "$name.csproj") -Raw)).Project.PropertyGroup.TargetFramework
    if($framework -notin 'net10.0-windows','net10.0-windows10.0.22621.0'){throw "Unexpected target framework: $id"}
    $bin=Join-Path $project "bin/Release/$framework"
    $dst=Join-Path $bundle $id
    foreach($suffix in '.exe','.dll','.deps.json','.runtimeconfig.json'){
        if(!(Test-Path -LiteralPath (Join-Path $bin "$name$suffix") -PathType Leaf)){throw "Missing $name$suffix"}
    }
    New-Item -ItemType Directory -Force $dst |Out-Null
    Get-ChildItem -LiteralPath $bin -File|Where-Object Extension -In '.dll','.json','.exe'|Copy-Item -Destination $dst
    if(Test-Path (Join-Path $bin 'runtimes')){Copy-Item (Join-Path $bin 'runtimes') -Destination $dst -Recurse -Force}
}
if($Shelf -or $Look -or $Workspace -or $Optics){Copy-StandaloneModule 'Clipboard'}
if($Look -or $Workspace -or $Optics){Copy-StandaloneModule 'Look';if(!$PublicPreview15){Copy-Item -LiteralPath 'docs/stages/SHELF_START.md' -Destination (Join-Path $bundle 'SHELF_START.md')}}
if($Workspace -or $Optics){Copy-StandaloneModule 'Workspace';if(!$PublicPreview15){Copy-Item -LiteralPath 'docs/stages/LOOK_START.md' -Destination (Join-Path $bundle 'LOOK_START.md')}}
if(!$PublicPreview15 -and $Optics){Copy-Item -LiteralPath 'docs/stages/WORKSPACE_START.md' -Destination (Join-Path $bundle 'WORKSPACE_START.md')}
if(!$PublicPreview15 -and $Ux){Copy-Item -LiteralPath 'docs/stages/OPTICS_START.md' -Destination (Join-Path $bundle 'OPTICS_START.md')}
if(!$PublicPreview15 -and $DockInteraction){Copy-Item -LiteralPath 'docs/stages/UX_START.md' -Destination (Join-Path $bundle 'UX_START.md')}
if(!$PublicPreview15 -and $Polish){Copy-Item -LiteralPath 'docs/stages/DOCK_INTERACTION_START.md' -Destination (Join-Path $bundle 'DOCK_INTERACTION_START.md')}
if($Drop){Copy-StandaloneModule 'Drop';if(!$PublicPreview15){Copy-Item -LiteralPath 'docs/stages/POLISH_START.md' -Destination (Join-Path $bundle 'POLISH_START.md')}}
if(!$PublicPreview15 -and $MacShell){Copy-Item -LiteralPath 'docs/stages/DROP_START.md' -Destination (Join-Path $bundle 'DROP_START.md')}
if(!$PublicPreview15 -and $Features){Copy-Item -LiteralPath 'docs/stages/MAC_SHELL_START.md' -Destination (Join-Path $bundle 'MAC_SHELL_START.md')}
if(!$PublicPreview15 -and $EdgeLine){Copy-Item -LiteralPath 'docs/stages/FEATURES_START.md' -Destination (Join-Path $bundle 'FEATURES_START.md')}
if(!$PublicPreview15 -and $UxHotfix){Copy-Item -LiteralPath 'docs/stages/UX_PATCH_START.md' -Destination (Join-Path $bundle 'UX_PATCH_START.md')}
if($Preview15){
    if(!$PublicPreview15){Copy-Item -LiteralPath 'docs/stages/UX_HOTFIX_START.md' -Destination (Join-Path $bundle 'UX_HOTFIX_START.md')}
    foreach($notice in 'LICENSE','THIRD_PARTY_NOTICES.md','README.md'){Copy-Item -LiteralPath $notice -Destination (Join-Path $bundle $notice)}
    $publicDocs=Join-Path $bundle 'docs';New-Item -ItemType Directory -Path $publicDocs |Out-Null
    foreach($doc in 'USER_GUIDE_EN.md','USER_GUIDE_RU.md','WINDOWS_SDK_REDISTRIBUTION.md'){Copy-Item -LiteralPath (Join-Path 'docs' $doc) -Destination (Join-Path $publicDocs $doc)}
}
if($PublicPreview15){[IO.File]::WriteAllText((Join-Path $bundle 'BUILD_INFO.json'),($publicBuild | ConvertTo-Json),[Text.UTF8Encoding]::new($false))}
if(Test-Path $guide){Copy-Item $guide "$bundle/START.md"}
Copy-Item docs/stages/cc/runtime-license.txt "$bundle/System.Management-LICENSE.txt"
Copy-Item "$((dotnet nuget locals global-packages --list) -replace '^.*?: ','')/system.management/10.0.6/THIRD-PARTY-NOTICES.TXT" $bundle
Compress-Archive -Path "$bundle/*" -DestinationPath "$bundle.zip" -Force
