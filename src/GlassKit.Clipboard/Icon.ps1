param([string]$Output=(Join-Path $PSScriptRoot 'GlassClipboard.ico'))
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../GlassKit.Design/IconEncoder.ps1"

# ClipboardMark.Parts is the source of truth (same seven rounded rectangles).
# Static application icon uses the existing Pearl text, base and accent colors.
$source=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '../GlassKit.Design/ClipboardMark.cs'))
$block=[regex]::Match($source,'Parts\s*=\s*\[([^\]]+)\]\s*;')
if(!$block.Success){throw 'ClipboardMark.Parts declaration not found'}
$parts=[regex]::Matches($block.Groups[1].Value,'\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*([0-2])\s*\)')
if($parts.Count -ne 7){throw 'ClipboardMark requires seven original rounded rectangles'}
$inks=@(New-GlassKitInk '26232B';New-GlassKitInk 'F6F4F5';New-GlassKitInk '6355AA')
$mark=[Windows.Media.DrawingGroup]::new();$dc=$mark.Open()
try{
    $dc.DrawRectangle([Windows.Media.Brushes]::Transparent,$null,[Windows.Rect]::new(0,0,32,32))
    foreach($p in $parts){
        $x=[int]$p.Groups[1].Value;$y=[int]$p.Groups[2].Value;$w=[int]$p.Groups[3].Value;$h=[int]$p.Groups[4].Value;$r=[int]$p.Groups[5].Value;$ink=[int]$p.Groups[6].Value
        if($x+$w -gt 32 -or $y+$h -gt 32 -or $w -eq 0 -or $h -eq 0){throw 'ClipboardMark geometry outside 32-unit view'}
        $dc.DrawRoundedRectangle($inks[$ink],$null,[Windows.Rect]::new($x,$y,$w,$h),$r,$r)
    }
}finally{$dc.Close()}
$mark.Freeze();Write-GlassKitIcon -Output $Output -Mark $mark
