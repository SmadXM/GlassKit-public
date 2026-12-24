param([Parameter(Mandatory)][string]$Output,[string]$Configuration='Release')
$ErrorActionPreference='Stop'
$vs=& "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
Import-Module "$vs/Common7/Tools/Microsoft.VisualStudio.DevShell.dll"
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
# Release uses a separately installed, serviced retail CRT; keep existing non-Release behavior.
$runtime=if($Configuration -eq 'Release'){'/MD'}else{'/MT'}
Push-Location $Output
try {
    cl /nologo /EHsc /std:c++20 /utf-8 /O2 $runtime /W3 /DUNICODE /D_UNICODE /DNOMINMAX /LD "$PSScriptRoot/Panel.cpp" /link /OUT:GlassKit.Rendering.Native.dll user32.lib gdi32.lib dwmapi.lib
    if($LASTEXITCODE){throw 'Native build failed'}
} finally { Pop-Location }