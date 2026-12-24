# Read-only dry-run contracts: no build, extraction, publication, or user profile access.
$ErrorActionPreference='Stop'
if(!(Test-Path -LiteralPath 'GlassKit.slnx')){throw 'Use the GlassKit checkout.'}
function Check([bool]$ok,[string]$name){if(!$ok){throw "FAIL $name"};"PASS $name"}
Check ((Get-Command ./tools/Pack09.ps1).Parameters.ContainsKey('MacShell') -and (Get-Command ./tools/Pack09.ps1).Parameters.ContainsKey('PlanOnly')) 'Pack09 declares new dry-run switches'
Check ((Get-Command ./tools/ReviewUx.ps1).Parameters.ContainsKey('MacShell') -and (Get-Command ./tools/ReviewUx.ps1).Parameters.ContainsKey('PlanOnly')) 'ReviewUx declares new dry-run switches'
$mac=./tools/Pack09.ps1 -MacShell -PlanOnly
Check ($mac.Bundle.EndsWith('GlassKit-0.9.11-mac-shell-win-x64')) 'new bundle name'
Check ($mac.Root.EndsWith('artifacts\mac-shell-acceptance') -or $mac.Root.EndsWith('artifacts/mac-shell-acceptance')) 'new output root distinct from Drop'
Check ($mac.Modules.Count -eq 8 -and $mac.Modules -contains 'Drop') 'all eight modules in MacShell plan'
Check ($mac.StartGuide -eq 'docs/stages/MAC_SHELL_START.md') 'new START guide'
$drop=./tools/Pack09.ps1 -Drop -PlanOnly
Check ($drop.Bundle.EndsWith('GlassKit-0.9.10-drop-win-x64') -and $drop.Modules.Count -eq 8 -and $drop.StartGuide -eq 'docs/stages/DROP_START.md') 'legacy Drop plan preserved'
$polish=./tools/Pack09.ps1 -Polish -PlanOnly
Check ($polish.Bundle.EndsWith('GlassKit-0.9.9-polish-win-x64') -and $polish.Modules.Count -eq 7) 'legacy Polish plan preserved'
$default=./tools/Pack09.ps1 -PlanOnly
Check ($default.Bundle.EndsWith('GlassKit-0.9.0-win-x64-autohide') -and $default.Modules.Count -eq 4) 'legacy default plan preserved'
$rejected=$false;try{./tools/Pack09.ps1 -MacShll -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*parameter*MacShll*'}
Check $rejected 'misspelled package switch cannot silently select legacy candidate'
$rejected=$false;try{./tools/Pack09.ps1 -MacShell -Drop -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select one acceptance package*'}
Check $rejected 'ambiguous MacShell + Drop package rejected before writing'
$review=./tools/ReviewUx.ps1 -MacShell -PlanOnly
Check ($review.Zip -eq $mac.Zip -and $review.Cases['MacShell'] -eq 'Dock --review-mac-shell' -and $review.Cases['Drop'] -eq 'Drop --review' -and $review.Cases['HubPolish'] -eq 'Hub --review-hub-polish') 'MacShell review resolves same archive, new fixture and legacy modules'
$old=./tools/ReviewUx.ps1 -Drop -PlanOnly
Check ($old.Zip -eq $drop.Zip -and !$old.Cases.Contains('MacShell') -and $old.Cases['Drop'] -eq 'Drop --review') 'legacy Drop review unchanged'
$rejected=$false;try{./tools/ReviewUx.ps1 -MacShll -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*parameter*MacShll*'}
Check $rejected 'misspelled review switch cannot silently select legacy candidate'
$rejected=$false;try{./tools/ReviewUx.ps1 -MacShell -Drop -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select MacShell or the earlier acceptance package*'}
Check $rejected 'ambiguous MacShell + Drop review rejected before extraction'
python -B -c "from tools.VerifyPortable import contract; m,g=contract('GlassKit-0.9.11-mac-shell-win-x64.zip'); assert len(m)==8 and 'Drop' in m and ('START.md','MAC_SHELL_START.md') in g and ('DROP_START.md','DROP_START.md') in g; m,g=contract('GlassKit-0.9.10-drop-win-x64.zip'); assert len(m)==8 and ('START.md','DROP_START.md') in g and ('DROP_START.md','DROP_START.md') not in g; m,g=contract('GlassKit-0.9.9-polish-win-x64.zip'); assert len(m)==7 and 'Drop' not in m and ('START.md','POLISH_START.md') in g; print('PASS verifier distinguishes three acceptance contracts')"
if($LASTEXITCODE){throw 'Verifier contract failed'}

# Independent 0.9.12 package plan and legacy compatibility.
Check ((Get-Command ./tools/Pack09.ps1).Parameters.ContainsKey('Features')) 'Pack09 declares Features switch'
Check ((Get-Command ./tools/ReviewUx.ps1).Parameters.ContainsKey('Features')) 'ReviewUx declares Features switch'
$features=./tools/Pack09.ps1 -Features -PlanOnly
Check ($features.Bundle.EndsWith('GlassKit-0.9.12-features-win-x64')) 'Features bundle name'
Check ($features.Root.EndsWith('artifacts\features-acceptance') -or $features.Root.EndsWith('artifacts/features-acceptance')) 'Features has fresh output root'
Check ($features.Root -ne $mac.Root -and $features.Root -ne $drop.Root -and ($features.Modules -join ',') -eq ($mac.Modules -join ',')) 'Features extends all eight prior modules in distinct root'
Check ($features.StartGuide -eq 'docs/stages/FEATURES_START.md') 'Features start guide'
$featuresReview=./tools/ReviewUx.ps1 -Features -PlanOnly
Check ($featuresReview.Root -eq $features.Root -and $featuresReview.Zip -eq $features.Zip) 'Features review resolves same package'
Check (@($review.Cases.Keys | Where-Object { !$featuresReview.Cases.Contains($_) -or $featuresReview.Cases[$_] -ne $review.Cases[$_] }).Count -eq 0) 'Features preserves every MacShell review'
Check ($featuresReview.Cases['Corners'] -eq 'Dock --review-corners') 'Features distinct Corners fixture'
Check ($featuresReview.SourceChecks['AudioQuickControls'] -eq 'tests/Audio03 --quick-controls') 'Features audio quick-controls source check'
Check ($featuresReview.SourceChecks['CaptureStandalone'] -eq 'tests/GlassKit.CaptureChecks') 'Features Capture standalone source check'
$rejected=$false;try{./tools/Pack09.ps1 -Features -MacShell -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select one acceptance package*'}
Check $rejected 'ambiguous Features + MacShell package rejected'
$rejected=$false;try{./tools/ReviewUx.ps1 -Features -MacShell -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select Features or the earlier acceptance package*'}
Check $rejected 'ambiguous Features + MacShell review rejected'
python -B -c "from tools.VerifyPortable import contract; m,g=contract('GlassKit-0.9.12-features-win-x64.zip'); assert len(m)==8 and 'Drop' in m and ('START.md','FEATURES_START.md') in g and ('MAC_SHELL_START.md','MAC_SHELL_START.md') in g and ('DROP_START.md','DROP_START.md') in g; m,g=contract('GlassKit-0.9.11-mac-shell-win-x64.zip'); assert ('START.md','MAC_SHELL_START.md') in g and ('MAC_SHELL_START.md','MAC_SHELL_START.md') not in g; print('PASS verifier distinguishes Features from MacShell')"
if($LASTEXITCODE){throw 'Features verifier contract failed'}

# Independent 0.9.13 EdgeLine patch retains the 0.9.12 acceptance suite.
Check ((Get-Command ./tools/Pack09.ps1).Parameters.ContainsKey('EdgeLine')) 'Pack09 declares EdgeLine switch'
Check ((Get-Command ./tools/ReviewUx.ps1).Parameters.ContainsKey('EdgeLine')) 'ReviewUx declares EdgeLine switch'
$edge=./tools/Pack09.ps1 -EdgeLine -PlanOnly
Check ($edge.Bundle.EndsWith('GlassKit-0.9.13-edge-line-win-x64')) 'EdgeLine bundle name'
Check ($edge.Root.EndsWith('artifacts\edge-line-acceptance') -or $edge.Root.EndsWith('artifacts/edge-line-acceptance')) 'EdgeLine has fresh output root'
Check ($edge.Root -notin @($features.Root,$mac.Root,$drop.Root) -and ($edge.Modules -join ',') -eq ($features.Modules -join ',')) 'EdgeLine extends all eight prior modules in distinct root'
Check ($edge.StartGuide -eq 'docs/stages/UX_PATCH_START.md') 'EdgeLine start guide'
$edgeReview=./tools/ReviewUx.ps1 -EdgeLine -PlanOnly
Check ($edgeReview.Root -eq $edge.Root -and $edgeReview.Zip -eq $edge.Zip) 'EdgeLine review resolves same package'
Check ($edgeReview.Cases.Count -ge 16 -and @($featuresReview.Cases.Keys | Where-Object { !$edgeReview.Cases.Contains($_) -or $edgeReview.Cases[$_] -ne $featuresReview.Cases[$_] }).Count -eq 0) 'EdgeLine preserves every Features portable fixture'
Check ($edgeReview.SourceChecks.Count -ge 2 -and @($featuresReview.SourceChecks.Keys | Where-Object { !$edgeReview.SourceChecks.Contains($_) -or $edgeReview.SourceChecks[$_] -ne $featuresReview.SourceChecks[$_] }).Count -eq 0) 'EdgeLine preserves every Features source fixture'
Check ($edgeReview.Cases['CenterOpening'] -eq 'ControlCenter --review-opening' -and !$featuresReview.Cases.Contains('CenterOpening')) 'EdgeLine adds isolated opening fixture only to patch'
Check ($edgeReview.SourceChecks['HubOfferStandalone'] -eq 'tests/GlassKit.HubOfferChecks' -and !$featuresReview.SourceChecks.Contains('HubOfferStandalone')) 'EdgeLine adds only patch-specific Hub offer fixture'
$rejected=$false;try{./tools/Pack09.ps1 -EdgeLine -Features -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select one acceptance package*'}
Check $rejected 'ambiguous EdgeLine + Features package rejected'
$rejected=$false;try{./tools/ReviewUx.ps1 -EdgeLine -Features -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select EdgeLine or the earlier acceptance package*'}
Check $rejected 'ambiguous EdgeLine + Features review rejected'
python -B -c "from tools.VerifyPortable import contract; m,g=contract('GlassKit-0.9.13-edge-line-win-x64.zip'); assert len(m)==8 and 'Clipboard' in m and 'Drop' in m and ('START.md','UX_PATCH_START.md') in g and ('FEATURES_START.md','FEATURES_START.md') in g and ('MAC_SHELL_START.md','MAC_SHELL_START.md') in g; m,g=contract('GlassKit-0.9.12-features-win-x64.zip'); assert ('START.md','FEATURES_START.md') in g and ('FEATURES_START.md','FEATURES_START.md') not in g; print('PASS verifier distinguishes EdgeLine from Features')"
if($LASTEXITCODE){throw 'EdgeLine verifier contract failed'}
# Independent 0.9.14 UxHotfix contract, preserving all prior package evidence.
$hotfix=./tools/Pack09.ps1 -UxHotfix -PlanOnly
$hotfixReview=./tools/ReviewUx.ps1 -UxHotfix -PlanOnly
Check ($hotfix.Bundle.EndsWith('GlassKit-0.9.14-ux-hotfix-win-x64') -and $hotfix.Root -notin @($edge.Root,$features.Root,$mac.Root,$drop.Root)) 'UxHotfix keeps separate immutable package root'
Check ($hotfix.StartGuide -eq 'docs/stages/UX_HOTFIX_START.md' -and ($hotfix.Modules -join ',') -eq ($edge.Modules -join ',')) 'UxHotfix eight modules and own guide'
Check ($hotfixReview.Zip -eq $hotfix.Zip -and $hotfixReview.Root -eq $hotfix.Root) 'UxHotfix review resolves same package'
Check (@($edgeReview.Cases.Keys | Where-Object { !$hotfixReview.Cases.Contains($_) -or $hotfixReview.Cases[$_] -ne $edgeReview.Cases[$_] }).Count -eq 0) 'UxHotfix preserves prior module checks'
Check (@($edgeReview.SourceChecks.Keys | Where-Object { !$hotfixReview.SourceChecks.Contains($_) -or $hotfixReview.SourceChecks[$_] -ne $edgeReview.SourceChecks[$_] }).Count -eq 0) 'UxHotfix preserves prior source checks'
Check ($hotfixReview.Cases['DropComposition'] -eq 'Drop --review-composition' -and $hotfixReview.Cases['InboxOpening'] -eq 'ControlCenter --review-inbox-open' -and $hotfixReview.Cases['DockClicks'] -eq 'Dock --review-dock-clicks') 'UxHotfix adds DWM and inbox paths'
$rejected=$false;try{./tools/Pack09.ps1 -UxHotfix -EdgeLine -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select one acceptance package*'}
Check $rejected 'ambiguous UxHotfix + EdgeLine package rejected'
$rejected=$false;try{./tools/ReviewUx.ps1 -UxHotfix -EdgeLine -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select UxHotfix or the earlier acceptance package*'}
Check $rejected 'ambiguous UxHotfix + EdgeLine review rejected'
python -B -c "from tools.VerifyPortable import contract; m,g=contract('GlassKit-0.9.14-ux-hotfix-win-x64.zip'); assert len(m)==8 and ('START.md','UX_HOTFIX_START.md') in g and ('UX_PATCH_START.md','UX_PATCH_START.md') in g and ('FEATURES_START.md','FEATURES_START.md') in g; m,g=contract('GlassKit-0.9.13-edge-line-win-x64.zip'); assert ('START.md','UX_PATCH_START.md') in g and ('UX_PATCH_START.md','UX_PATCH_START.md') not in g; print('PASS verifier distinguishes UxHotfix from EdgeLine')"
if($LASTEXITCODE){throw 'UxHotfix verifier contract failed'}
# Private 0.9.15-preview extends every 0.9.14 acceptance path, but does not publish.
$preview=./tools/Pack09.ps1 -Preview15 -PlanOnly
$previewReview=./tools/ReviewUx.ps1 -Preview15 -PlanOnly
Check ($preview.Bundle.EndsWith('GlassKit-0.9.15-preview-win-x64') -and $preview.Root -notin @($hotfix.Root,$edge.Root,$features.Root,$mac.Root,$drop.Root)) 'Preview15 separate immutable root'
Check ($preview.StartGuide -eq 'docs/stages/PREVIEW15_START.md' -and ($preview.Modules -join ',') -eq ($hotfix.Modules -join ',')) 'Preview15 eight modules and own guide'
Check ($previewReview.Zip -eq $preview.Zip -and $previewReview.Root -eq $preview.Root) 'Preview15 review resolves same package'
Check (@($hotfixReview.Cases.Keys | Where-Object { !$previewReview.Cases.Contains($_) -or $previewReview.Cases[$_] -ne $hotfixReview.Cases[$_] }).Count -eq 0) 'Preview15 retains every hotfix portable fixture'
Check (@($hotfixReview.SourceChecks.Keys | Where-Object { !$previewReview.SourceChecks.Contains($_) -or $previewReview.SourceChecks[$_] -ne $hotfixReview.SourceChecks[$_] }).Count -eq 0) 'Preview15 retains source checks'
Check ($previewReview.RequireVersionLabels -and $previewReview.Cases['LauncherIcons'] -eq 'Dock --review-launcher-icons' -and $previewReview.Cases['LauncherVisual'] -eq 'Dock --review-launcher-visual' -and $previewReview.Cases['LauncherComposition'] -eq 'Dock --review-launcher-composition' -and $previewReview.SourceChecks['TelemetryStandalone'] -eq 'tests/GlassKit.TelemetryChecks') 'Preview15 adds label/launcher/telemetry evidence'
$rejected=$false;try{./tools/Pack09.ps1 -Preview15 -UxHotfix -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select one acceptance package*'}
Check $rejected 'ambiguous Preview15 + UxHotfix package rejected'
$rejected=$false;try{./tools/ReviewUx.ps1 -Preview15 -UxHotfix -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select Preview15 or the earlier acceptance package*'}
Check $rejected 'ambiguous Preview15 + UxHotfix review rejected'
python -B -c "from tools.VerifyPortable import contract; m,g=contract('GlassKit-0.9.15-preview-win-x64.zip'); assert len(m)==8 and ('START.md','PREVIEW15_START.md') in g and ('UX_HOTFIX_START.md','UX_HOTFIX_START.md') in g; m,g=contract('GlassKit-0.9.14-ux-hotfix-win-x64.zip'); assert ('START.md','UX_HOTFIX_START.md') in g and ('UX_HOTFIX_START.md','UX_HOTFIX_START.md') not in g; print('PASS verifier distinguishes Preview15 from UxHotfix')"
if($LASTEXITCODE){throw 'Preview15 verifier contract failed'}

# Public preview has a fresh root and a public-only documentation contract.
$public=./tools/Pack09.ps1 -PublicPreview15 -PlanOnly
$publicReview=./tools/ReviewUx.ps1 -PublicPreview15 -PlanOnly
Check ($public.Bundle.EndsWith('GlassKit-0.9.15-preview-win-x64-public') -and $public.Root -ne $preview.Root) 'PublicPreview15 separate immutable root'
Check ($public.StartGuide -eq 'docs/stages/PREVIEW15_START.md' -and ($public.Modules -join ',') -eq ($preview.Modules -join ',') -and $public.PublicGuidesOnly) 'PublicPreview15 eight modules and no historical archive guides'
Check ($publicReview.Zip -eq $public.Zip -and $publicReview.Root -eq $public.Root) 'PublicPreview15 review resolves exact package'
Check (@($previewReview.Cases.Keys | Where-Object {!$publicReview.Cases.Contains($_) -or $publicReview.Cases[$_] -ne $previewReview.Cases[$_]}).Count -eq 0 -and @($previewReview.SourceChecks.Keys | Where-Object {!$publicReview.SourceChecks.Contains($_) -or $publicReview.SourceChecks[$_] -ne $previewReview.SourceChecks[$_]}).Count -eq 0) 'PublicPreview15 retains all preview review modes'
Check ($publicReview.RequireVersionLabels -and ($publicReview.ExtraChecks -join ',') -eq 'NativeRuntime,OwnedIcons,WeatherAttribution') 'PublicPreview15 additional CRT, owned icon and weather evidence'
$rejected=$false;try{./tools/Pack09.ps1 -PublicPreview15 -Preview15 -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select one acceptance package*'}
Check $rejected 'ambiguous PublicPreview15 + Preview15 package rejected'
$rejected=$false;try{./tools/ReviewUx.ps1 -PublicPreview15 -Preview15 -PlanOnly | Out-Null}catch{$rejected=$_.Exception.Message -like '*Select PublicPreview15 or the earlier acceptance package*'}
Check $rejected 'ambiguous PublicPreview15 + Preview15 review rejected'
python -B -c "from tools.VerifyPortable import contract; m,g=contract('GlassKit-0.9.15-preview-win-x64-public.zip'); assert len(m)==8 and g==[('START.md','PREVIEW15_START.md')]; print('PASS public verifier excludes all historical archive guides')"
if($LASTEXITCODE){throw 'PublicPreview15 verifier contract failed'}
