param([string]$Output=(Join-Path $PSScriptRoot 'GlassKit.ico'))
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../GlassKit.Design/IconEncoder.ps1"

# HubMark.Faces is the source of truth; these are the original folded G panes.
# Static application icon palette intentionally sits between Pearl and Twilight.
$source=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'HubMark.cs'))
$block=[regex]::Match($source,'Faces\s*=\s*\[([^\]]+)\]\s*;')
if(!$block.Success){throw 'HubMark.Faces declaration not found'}
$faces=[regex]::Matches($block.Groups[1].Value,'"([MLZmlz0-9.,\s]+)"')
if($faces.Count -ne 3){throw 'HubMark requires three original polygon faces'}
$inks=@(New-GlassKitInk 'BEB3F2';New-GlassKitInk '8876C4';New-GlassKitInk '66559E')
$mark=[Windows.Media.DrawingGroup]::new();$dc=$mark.Open()
try{
    $dc.DrawRectangle([Windows.Media.Brushes]::Transparent,$null,[Windows.Rect]::new(0,0,32,32))
    for($i=0;$i -lt $faces.Count;$i++){$dc.DrawGeometry($inks[$i],$null,[Windows.Media.Geometry]::Parse($faces[$i].Groups[1].Value))}
}finally{$dc.Close()}
$mark.Freeze();Write-GlassKitIcon -Output $Output -Mark $mark
