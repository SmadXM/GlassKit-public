$ErrorActionPreference="Stop"
Add-Type -AssemblyName System.Drawing
$path="$PSScriptRoot/../../src/GlassKit.Audio/GlassAudio.ico"
$sizes=16,20,24,32,40,48,64,128,256
$writer=[IO.BinaryWriter]::new([IO.File]::Create($path))
try{
 $writer.Write([uint32]65536)
 $writer.Write([uint16]$sizes.Count)
 $offset=6+16*$sizes.Count
 $data=@()
 foreach($n in $sizes){
    $bmp=[Drawing.Bitmap]::new($n,$n)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($n/64,$n/64)
    $tile=[Drawing.Drawing2D.GraphicsPath]::new()
    foreach($corner in @(@(1,1,180),@(31,1,270),@(31,31,0),@(1,31,90))){
        $tile.AddArc($corner[0],$corner[1],32,32,$corner[2],90)
    }
    $tile.CloseFigure()
    $brush=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(56,60),[Drawing.Color]::FromArgb(87,190,224),[Drawing.Color]::FromArgb(31,65,136))
    $g.FillPath($brush,$tile)
    $pen=[Drawing.Pen]::new([Drawing.Color]::White,5)
    $pen.StartCap='Round';$pen.EndCap='Round'
    $x=12
    foreach($v in 4,11,18,8,13){$g.DrawLine($pen,$x,(32-$v),$x,(32+$v));$x+=10}
    $m=[IO.MemoryStream]::new()
    $bmp.Save($m,[Drawing.Imaging.ImageFormat]::Png)
    $data+=,($m.ToArray())
    $writer.Write([int](257*($n%256)))
    $writer.Write([uint16]1);$writer.Write([uint16]32)
    $writer.Write([int]$m.Length);$writer.Write([int]$offset)
    $offset+=$m.Length
    foreach($item in $pen,$tile,$brush,$g,$bmp,$m){$item.Dispose()}
 }
 foreach($bytes in $data){$writer.Write([byte[]]$bytes)}
}finally{$writer.Dispose()}