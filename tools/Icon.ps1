param([string]$OutputPath = (Join-Path $PSScriptRoot '..\assets\Qige.ico'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
function New-RoundedShape([float]$x,[float]$y,[float]$w,[float]$h,[float]$r) {
    $p=[System.Drawing.Drawing2D.GraphicsPath]::new()
    $d=$r*2
    $p.AddArc($x,$y,$d,$d,180,90)
    $p.AddArc($x+$w-$d,$y,$d,$d,270,90)
    $p.AddArc($x+$w-$d,$y+$h-$d,$d,$d,0,90)
    $p.AddArc($x,$y+$h-$d,$d,$d,90,90)
    $p.CloseFigure()
    return $p
}
$sizes=16,24,32,48,64,128,256
$stream=[IO.File]::Create($OutputPath)
$bin=[IO.BinaryWriter]::new($stream)
$bin.Write([uint16]0)
$bin.Write([uint16]1)
$bin.Write([uint16]$sizes.Length)
$offset=6+16*$sizes.Length
$images=@()
foreach($s in $sizes) {
    $bmp=[Drawing.Bitmap]::new($s,$s)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform(($s/128),($s/128))
    $bg=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(15,0),[Drawing.Point]::new(110,120),[Drawing.ColorTranslator]::FromHtml('#3888FF'),[Drawing.ColorTranslator]::FromHtml('#3047D9'))
    $g.FillPath($bg,(New-RoundedShape 3 3 122 122 31))
    $light=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#73F5DE'))
    $g.FillPath([Drawing.Brushes]::White,(New-RoundedShape 25 26 34 34 8))
    $g.FillPath([Drawing.Brushes]::White,(New-RoundedShape 25 69 34 34 8))
    $g.FillPath([Drawing.Brushes]::White,(New-RoundedShape 68 69 34 34 8))
    $g.TranslateTransform(87,41)
    $g.RotateTransform(14)
    $g.FillPath($light,(New-RoundedShape -17 -17 34 34 8))
    $buf=[IO.MemoryStream]::new()
    $bmp.Save($buf,[Drawing.Imaging.ImageFormat]::Png)
    $data=$buf.ToArray()
    $images+=,$data
    $bin.Write([byte]($s%256))
    $bin.Write([byte]($s%256))
    $bin.Write([uint16]0)
    $bin.Write([uint16]1)
    $bin.Write([uint16]32)
    $bin.Write([int]$data.Length)
    $bin.Write([int]$offset)
    $offset+=$data.Length
    $g.Dispose()
    $bmp.Dispose()
    $light.Dispose()
    $bg.Dispose()
    $buf.Dispose()
}
foreach($image in $images){$bin.Write([byte[]]$image)}
$bin.Dispose()