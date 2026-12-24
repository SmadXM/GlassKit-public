# Windows PowerShell -STA. Verifies generated ICOs against committed binaries.
# Only two project-owned vector icons are tested; the source tree is not modified.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName WindowsBase,PresentationCore
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$specs=@(
 @{Name='Hub';Script='src/GlassKit.Hub/Icon.ps1';Icon='src/GlassKit.Hub/GlassKit.ico';Colors=@('BEB3F2','8876C4','66559E')},
 @{Name='Clipboard';Script='src/GlassKit.Clipboard/Icon.ps1';Icon='src/GlassKit.Clipboard/GlassClipboard.ico';Colors=@('26232B','F6F4F5','6355AA')}
)
$sizes=16,20,24,32,40,48,64,96,128,256
$temp=[IO.Path]::Combine([IO.Path]::GetTempPath(),"GlassKit-owned-ico-"+[guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($temp)|Out-Null
$owned=[System.Collections.Generic.List[string]]::new()
try{
 foreach($spec in $specs){
  $script=Join-Path $root $spec.Script
  if(!(Test-Path -LiteralPath $script -PathType Leaf)){throw "Missing generator for $($spec.Name)"}
  $a=Join-Path $temp "$($spec.Name)-a.ico";$b=Join-Path $temp "$($spec.Name)-b.ico"
  $owned.Add($a);$owned.Add($b)
  & $script -Output $a; & $script -Output $b
  $hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $a).Hash
  if($hash -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $b).Hash -or $hash -ne (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $root $spec.Icon)).Hash){throw "$($spec.Name) deterministic/repository byte mismatch"}
  $bytes=[IO.File]::ReadAllBytes($a)
  if([BitConverter]::ToUInt16($bytes,0) -ne 0 -or [BitConverter]::ToUInt16($bytes,2) -ne 1 -or [BitConverter]::ToUInt16($bytes,4) -ne $sizes.Count){throw 'ICO header'}
  $next=6+16*$sizes.Count
  for($i=0;$i -lt $sizes.Count;$i++){
   $n=$sizes[$i];$entry=6+16*$i;$d=if($n -eq 256){0}else{$n}
   $length=[BitConverter]::ToUInt32($bytes,$entry+8);$offset=[BitConverter]::ToUInt32($bytes,$entry+12)
   if($bytes[$entry] -ne $d -or $bytes[$entry+1] -ne $d -or $bytes[$entry+2] -ne 0 -or $bytes[$entry+3] -ne 0 -or [BitConverter]::ToUInt16($bytes,$entry+4) -ne 1 -or [BitConverter]::ToUInt16($bytes,$entry+6) -ne 32 -or $offset -ne $next -or $length -gt $bytes.Length-$offset){throw "$($spec.Name) invalid frame directory $n"}
   # The encoder may emit standard color/DPI chunks, but not time, text,
   # provenance from another source image, or camera/private metadata.
   $position=[int]$offset+8;$end=[int]($offset+$length);$lastChunk=''
   while($position+12 -le $end){
    $chunkLength=[Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($bytes,$position))
    $lastChunk=[Text.Encoding]::ASCII.GetString($bytes,$position+4,4)
    if($chunkLength -lt 0 -or $chunkLength -gt $end-$position-12 -or $lastChunk -notin @('IHDR','IDAT','IEND','gAMA','pHYs','sRGB')){throw "$($spec.Name) unexpected PNG chunk $lastChunk"}
    $position+=12+$chunkLength
   }
   if($position -ne $end -or $lastChunk -ne 'IEND'){throw "$($spec.Name) invalid PNG extent"}
   $stream=[IO.MemoryStream]::new($bytes,[int]$offset,[int]$length,$false)
   try{
    $decoder=[Windows.Media.Imaging.PngBitmapDecoder]::new($stream,[Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,[Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
    if($decoder.Frames.Count -ne 1 -or $decoder.Frames[0].PixelWidth -ne $n -or $decoder.Frames[0].PixelHeight -ne $n){throw "$($spec.Name) wrong PNG dimensions $n"}
    $bitmap=[Windows.Media.Imaging.FormatConvertedBitmap]::new($decoder.Frames[0],[Windows.Media.PixelFormats]::Bgra32,$null,0)
    $pixels=[byte[]]::new($n*$n*4);$bitmap.CopyPixels($pixels,$n*4,0)
    $transparent=0;$opaque=0;$antialiased=0;$colors=[System.Collections.Generic.HashSet[string]]::new()
    for($p=0;$p -lt $pixels.Length;$p+=4){
     switch($pixels[$p+3]){0{$transparent++}255{$opaque++;[void]$colors.Add(('{0:X2}{1:X2}{2:X2}' -f $pixels[$p+2],$pixels[$p+1],$pixels[$p]))}default{$antialiased++}}
    }
    if($transparent -eq 0 -or $opaque -eq 0 -or $antialiased -eq 0 -or $pixels[3] -ne 0){throw "$($spec.Name) missing transparent/opaque/AA pixels at $n"}
    if($n -ge 24){foreach($color in $spec.Colors){if(!$colors.Contains($color)){throw "$($spec.Name) missing expected opaque vector palette $color at $n"}}}
    "PASS $($spec.Name) ${n}px 32-bit PNG alpha: transparent=$transparent opaque=$opaque AA=$antialiased"
   }finally{$stream.Dispose()}
   $next+=$length
  }
  if($next -ne $bytes.Length){throw "$($spec.Name) unexpected trailing bytes"}
  "PASS $($spec.Name) two independent renders and committed ICO byte-identical SHA256=$hash"
 }
}finally{
 foreach($file in $owned){if([IO.File]::Exists($file)){[IO.File]::Delete($file)}}
 [IO.Directory]::Delete($temp)
}
