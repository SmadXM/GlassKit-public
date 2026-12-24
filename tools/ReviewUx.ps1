# Run from the repository root. Runs only fixture modes against this exact local SDK build.
[CmdletBinding()]
param([switch]$DockInteraction,[switch]$Polish,[switch]$Drop,[switch]$MacShell,[switch]$Features,[switch]$EdgeLine,[switch]$UxHotfix,[switch]$Preview15,[switch]$PublicPreview15,[switch]$RequireVersionLabels,[switch]$PlanOnly)
if($PublicPreview15 -and ($Preview15 -or $UxHotfix -or $EdgeLine -or $Features -or $MacShell -or $Drop -or $Polish -or $DockInteraction)){throw 'Select PublicPreview15 or the earlier acceptance package.'}
if($Preview15 -and ($UxHotfix -or $EdgeLine -or $Features -or $MacShell -or $Drop -or $Polish -or $DockInteraction)){throw 'Select Preview15 or the earlier acceptance package.'}
if($UxHotfix -and ($EdgeLine -or $Features -or $MacShell -or $Drop -or $Polish -or $DockInteraction)){throw 'Select UxHotfix or the earlier acceptance package.'}
if($EdgeLine -and ($Features -or $MacShell -or $Drop -or $Polish -or $DockInteraction)){throw 'Select EdgeLine or the earlier acceptance package.'}
if($Features -and ($MacShell -or $Drop -or $Polish -or $DockInteraction)){throw 'Select Features or the earlier acceptance package.'}
if($MacShell -and ($Drop -or $Polish -or $DockInteraction)){throw 'Select MacShell or the earlier acceptance package.'}
if($PublicPreview15){$Preview15=$true}
if($Preview15){$UxHotfix=$true;$RequireVersionLabels=$true}
if($UxHotfix){$EdgeLine=$true}
if($EdgeLine){$Features=$true}
if($Features){$MacShell=$true}
if($MacShell){$Drop=$true}
if($Drop){$Polish=$true}
if($Polish){$DockInteraction=$true}
$ErrorActionPreference='Stop'
$root=(Get-Location).Path
if(!(Test-Path -LiteralPath 'GlassKit.slnx')){throw 'Use the GlassKit checkout.'}
$accept=Join-Path $root $(if($PublicPreview15){'artifacts/public-preview15-acceptance'}elseif($Preview15){'artifacts/preview15-acceptance'}elseif($UxHotfix){'artifacts/ux-hotfix-acceptance'}elseif($EdgeLine){'artifacts/edge-line-acceptance'}elseif($Features){'artifacts/features-acceptance'}elseif($MacShell){'artifacts/mac-shell-acceptance'}elseif($Drop){'artifacts/drop-acceptance'}elseif($Polish){'artifacts/polish-acceptance'}elseif($DockInteraction){'artifacts/dock-interaction-acceptance'}else{'artifacts/ux-acceptance'})
$zip=Join-Path $accept $(if($PublicPreview15){'GlassKit-0.9.15-preview-win-x64-public.zip'}elseif($Preview15){'GlassKit-0.9.15-preview-win-x64.zip'}elseif($UxHotfix){'GlassKit-0.9.14-ux-hotfix-win-x64.zip'}elseif($EdgeLine){'GlassKit-0.9.13-edge-line-win-x64.zip'}elseif($Features){'GlassKit-0.9.12-features-win-x64.zip'}elseif($MacShell){'GlassKit-0.9.11-mac-shell-win-x64.zip'}elseif($Drop){'GlassKit-0.9.10-drop-win-x64.zip'}elseif($Polish){'GlassKit-0.9.9-polish-win-x64.zip'}elseif($DockInteraction){'GlassKit-0.9.8-dock-interaction-win-x64.zip'}else{'GlassKit-0.9.7-ux-win-x64.zip'})
$cases=[ordered]@{
  Workspace='Workspace --review';Look='Look --review';Dock='Dock --review-geometry';Audio='Audio --review-geometry'
  Twilight='ControlCenter --review-panels';Clipboard='Clipboard --review';NativeDock='Dock --review-optical'
  NativeAudio='Audio --review-optical';Pearl='ControlCenter --review-pearl';RepeatDock='Dock --review-repeat'
}
if($DockInteraction){$cases['DockInteraction']='Dock --review-dock-interaction'}
if($Polish){$cases['DockPolish']='Dock --review-dock-polish';$cases['HubPolish']='Hub --review-hub-polish'}
if($Drop){$cases['Drop']='Drop --review'}
if($MacShell){$cases['MacShell']='Dock --review-mac-shell'}
if($Features){$cases['Corners']='Dock --review-corners'}
if($EdgeLine){$cases['CenterOpening']='ControlCenter --review-opening'}
if($UxHotfix){$cases['DropComposition']='Drop --review-composition';$cases['InboxOpening']='ControlCenter --review-inbox-open';$cases['DockClicks']='Dock --review-dock-clicks'}
if($Preview15){$cases['LauncherIcons']='Dock --review-launcher-icons';$cases['LauncherVisual']='Dock --review-launcher-visual';$cases['LauncherComposition']='Dock --review-launcher-composition'}
$sourceChecks=[ordered]@{}
if($Features){
    $sourceChecks['AudioQuickControls']='tests/Audio03 --quick-controls'
    $sourceChecks['CaptureStandalone']='tests/GlassKit.CaptureChecks'
}
if($EdgeLine){$sourceChecks['HubOfferStandalone']='tests/GlassKit.HubOfferChecks'}
if($Preview15){$sourceChecks['TelemetryStandalone']='tests/GlassKit.TelemetryChecks'}
if($RequireVersionLabels -and !$UxHotfix){throw 'Version label evidence requires the UxHotfix or a newer review plan.'}
if($PlanOnly){
    $plan=[ordered]@{Root=$accept;Zip=$zip;Cases=$cases}
    if($Features){$plan['SourceChecks']=$sourceChecks}
    if($RequireVersionLabels){$plan['RequireVersionLabels']=$true}
    if($PublicPreview15){$plan['ExtraChecks']=@('NativeRuntime','OwnedIcons','WeatherAttribution')}
    [pscustomobject]$plan;return
}
python -B tools/VerifyPortable.py $zip
if($LASTEXITCODE){throw 'Portable payload check failed'}
$run=Join-Path $accept ('review-'+[Guid]::NewGuid().ToString('N'))
$bin=Join-Path $run 'bin';$checks=Join-Path $run 'results'
New-Item -ItemType Directory -Path $checks | Out-Null
Expand-Archive -LiteralPath $zip -DestinationPath $bin
$pass=@()
foreach($c in $cases.GetEnumerator()){
    $module,$flag=$c.Value.Split(' ')
    $exe=Join-Path $bin "$module/GlassKit.$module.exe"
    & $exe $flag (Join-Path $checks $c.Key) | Out-Default
    if($LASTEXITCODE){throw "$module $flag failed (exit $LASTEXITCODE); output: $checks"}
    $pass+="PASS $module $flag"
}
if($UxHotfix){
    foreach($theme in 'Twilight','Pearl'){
        if(!(Select-String -LiteralPath (Join-Path $checks "$theme/CalendarWheel.txt") -Pattern '^PASS ' -Quiet)){throw "Calendar fixture missing: $theme"}
    }
    $icon=Join-Path $checks 'DockPolish/DockPolish.txt'
    if(!(Select-String -LiteralPath $icon -Pattern '^PASS real DComp overlay pixels opaque and sharp' -Quiet)){throw 'Actual icon pixel fixture missing'}
    $clicks=Join-Path $checks 'DockClicks/DockClickChecks.txt'
    $clickPass=@(Select-String -LiteralPath $clicks -Pattern '^PASS ')
    if($clickPass.Count -lt 20 -or (Select-String -LiteralPath $clicks -Pattern '^FAIL ' -Quiet)){throw 'Native dock clicks evidence missing or failed'}
    $inbox=Join-Path $checks 'InboxOpening/inbox-opening.txt'
    if(!(Select-String -LiteralPath $inbox -Pattern '^PASS ' -Quiet) -or (Select-String -LiteralPath $inbox -Pattern '^FAIL ' -Quiet)){throw 'Inbox opening evidence missing or failed'}
    $composition=Join-Path $checks 'DropComposition/CompositionChecks.txt'
    if(!(Select-String -LiteralPath $composition -Pattern '^RESULT PASS$' -Quiet)){throw 'Drop composition fixture missing'}
}
if($Preview15){
    $dropLog=Join-Path $checks 'Drop/checks.txt'
    foreach($theme in 'Pearl','Twilight'){if(!(Select-String -LiteralPath $dropLog -Pattern "^PASS ${theme}: confirmed clear removes all references including pinned, preserves originals/settings" -Quiet)){throw "Missing compact clear evidence: $theme"}}
    $hoverLog=Join-Path $checks 'DockPolish/DockPolish.txt'
    if(!(Select-String -LiteralPath $hoverLog -Pattern '^PASS app hover/open with magnification: no backing or active marker' -Quiet)){throw 'Missing GPU app hover evidence'}
    $trayLog=Join-Path $checks 'DockInteraction/DockInteraction.txt'
    if(!(Select-String -LiteralPath $trayLog -Pattern '^PASS second native activation and close repeat without anchor drift' -Quiet)){throw 'Missing native tray anchor evidence'}
    $launchIcons=Join-Path $checks 'LauncherIcons/launcher-icons.txt'
    if(!(Select-String -LiteralPath $launchIcons -Pattern '^PASS 81st icon evicts oldest; bounded cache' -Quiet) -or (Select-String -LiteralPath $launchIcons -Pattern '^FAIL ' -Quiet)){throw 'Missing launcher icon queue evidence'}
    foreach($log in 'LauncherVisual/LauncherVisualChecks.txt','LauncherComposition/LauncherCompositionChecks.txt'){
        if(!(Select-String -LiteralPath (Join-Path $checks $log) -Pattern '^RESULT PASS$' -Quiet)){throw "Missing Launcher visual/composition evidence: $log"}
    }
}
if($PublicPreview15){
    $native=@((Join-Path $bin 'Audio/GlassKit.Rendering.Native.dll'),(Join-Path $bin 'Dock/GlassKit.Rendering.Native.dll'))
    & ./tests/GlassKit.Checks/NativeRuntime.ps1 -NativePath $native | Tee-Object -FilePath (Join-Path $checks 'NativeRuntime.txt')
    if(@(Select-String -LiteralPath (Join-Path $checks 'NativeRuntime.txt') -Pattern '^PASS Release native imports external retail CRT:').Count -ne 2){throw 'Both extracted native DLLs must import separate retail CRT.'}
    $pass+='PASS extracted NativeRuntime (Audio and Dock)'
    & powershell.exe -NoProfile -STA -File ./tests/GlassKit.Checks/OwnedIcons.ps1 | Tee-Object -FilePath (Join-Path $checks 'OwnedIcons.txt')
    if($LASTEXITCODE -ne 0 -or @(Select-String -LiteralPath (Join-Path $checks 'OwnedIcons.txt') -Pattern '^PASS ').Count -ne 22){throw 'Owned icon provenance fixture failed.'}
    $pass+='PASS source OwnedIcons'
    foreach($theme in 'Twilight','Pearl'){
        $weather=Join-Path $checks "$theme/weather-attribution.txt"
        if(@(Select-String -LiteralPath $weather -Pattern '^PASS ').Count -ne 6 -or !(Select-String -LiteralPath $weather -Pattern '^PASS shared Hub geocoder credits and fixed explicit links' -Quiet)){throw "Weather and GeoNames credit fixture missing: $theme"}
    }
    if(!(Select-String -LiteralPath (Join-Path $checks 'NativeDock/WeatherAttribution.txt') -Pattern '^PASS wide/compact weather distinct source and widget hitboxes' -Quiet)){throw 'Native Dock weather attribution fixture missing.'}
    $pass+='PASS weather/GeoNames attribution (both themes and native Dock)'
}
if($RequireVersionLabels){
    $labelLog=Join-Path $checks 'HubPolish/hub-polish.txt'
    foreach($theme in 'Pearl','Twilight'){
        foreach($assertion in 'compiled assembly and DLL version match ','visible footer matches compiled version ','visible About matches compiled version ','About footer remains same compiled version'){
            if(!(Select-String -LiteralPath $labelLog -Pattern "^PASS $theme $assertion" -Quiet)){throw "Both theme version-label evidence required: $theme / $assertion"}
        }
    }
}
foreach($flag in @('--optics','--styles','--ux-hub')){
    dotnet run --project tests/GlassKit.Checks -c Release --no-build -- $flag (Join-Path $checks $flag.Substring(2))
    if($LASTEXITCODE){throw "$flag failed"};$pass+="PASS GlassKit.Checks $flag"
}
foreach($c in $sourceChecks.GetEnumerator()){
    $project,$flag=$c.Value.Split(' ')
    $log=Join-Path $checks ($c.Key+'.txt')
    if($flag){dotnet run --project $project -c Release --no-build -- $flag | Tee-Object -FilePath $log}
    else{
        # Standalone checks are outside GlassKit.slnx; compile only the specified fixture project.
        dotnet run --project $project -c Release -warnaserror | Tee-Object -FilePath $log
    }
    if($LASTEXITCODE){throw "$project $flag failed (exit $LASTEXITCODE); output: $checks"}
    $pass+=("PASS $project $flag").TrimEnd()
}
dotnet run --project tests/GlassKit.Checks -c Release --no-build
if($LASTEXITCODE){throw 'Core checks failed'}
$pass+='PASS GlassKit.Checks (core)'
$pass | Set-Content -LiteralPath (Join-Path $checks 'summary.txt') -Encoding utf8
$pass
"RESULTS=$checks"
