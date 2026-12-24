# Shared deterministic multi-frame ICO encoder for GlassKit's own marks.
# Run the module generators in Windows PowerShell -STA; no external assets,
# downloads, fonts, image files, metadata or third-party drawing packages.
$ErrorActionPreference='Stop'
if([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA'){throw 'Use powershell.exe -NoProfile -STA'}
Add-Type -AssemblyName WindowsBase,PresentationCore

function New-GlassKitInk([string]$Rgb){
    if($Rgb -notmatch '^[0-9A-Fa-f]{6}$'){throw 'Expected RGB hex'}
    $brush=[Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb([Convert]::ToByte($Rgb.Substring(0,2),16),[Convert]::ToByte($Rgb.Substring(2,2),16),[Convert]::ToByte($Rgb.Substring(4,2),16)))
    $brush.Freeze();return $brush
}

function Write-GlassKitIcon([string]$Output,[Windows.Media.DrawingGroup]$Mark){
    # The historic product ICOs use these exact 10 sizes and 32-bit PNG alpha.
    $sizes=16,20,24,32,40,48,64,96,128,256
    $frames=[System.Collections.Generic.List[byte[]]]::new()
    foreach($n in $sizes){
        $visual=[Windows.Media.DrawingVisual]::new();$dc=$visual.RenderOpen()
        try{
            $dc.PushTransform([Windows.Media.ScaleTransform]::new(($n/32.0),($n/32.0)))
            $dc.DrawDrawing($Mark);$dc.Pop()
        }finally{$dc.Close()}
        $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bmp.Render($visual);$bmp.Freeze()
        $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
        # BitmapFrame is built from fresh pixels only: no old ICO, image metadata or timestamps.
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
        $png=[IO.MemoryStream]::new()
        try{$encoder.Save($png);$frames.Add($png.ToArray())}finally{$png.Dispose()}
    }
    $result=[IO.MemoryStream]::new();$writer=[IO.BinaryWriter]::new($result)
    try{
        $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$sizes.Count)
        $offset=6+16*$sizes.Count
        for($i=0;$i -lt $sizes.Count;$i++){
            $d=[byte]($sizes[$i]%256)
            $writer.Write($d);$writer.Write($d);$writer.Write([byte]0);$writer.Write([byte]0)
            $writer.Write([uint16]1);$writer.Write([uint16]32)
            $writer.Write([uint32]$frames[$i].Length);$writer.Write([uint32]$offset)
            $offset+=$frames[$i].Length
        }
        foreach($frame in $frames){$writer.Write([byte[]]$frame)}
        $writer.Flush()
        [IO.File]::WriteAllBytes([IO.Path]::GetFullPath($Output),$result.ToArray())
    }finally{$writer.Dispose();$result.Dispose()}
}
