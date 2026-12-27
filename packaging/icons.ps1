# Draw the same Q mark used by the Avalonia header at each native icon size.
param([switch]$WindowsOnly, [switch]$SignatureOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing,PresentationCore
$source = Get-Content "$PSScriptRoot/../src/QuantumOps/MainWindow.cs" -Raw
if ($source -notmatch 'const string LogoPath\s*=\s*"([^"]+)"') { throw 'Missing desktop LogoPath.' }
$logo = [Windows.Media.Geometry]::Parse($Matches[1]).GetFlattenedPathGeometry()
$palette = Get-Content "$PSScriptRoot/../src/QuantumOps/AppPreferences.cs" -Raw
if ($palette -notmatch 'const string Mint\s*=\s*"(#[A-Fa-f0-9]{6})"') { throw 'Missing mint brand color.' }
$brand = [Drawing.ColorTranslator]::FromHtml($Matches[1])
$midnight = [Drawing.ColorTranslator]::FromHtml('#050C0D')
$bounds = $logo.Bounds
$figure = $logo.Figures[0]
if ($logo.Figures.Count -ne 1 -or !$figure.IsClosed -or $figure.Segments.Count -ne 1 -or
    $figure.Segments[0] -isnot [Windows.Media.PolyLineSegment]) { throw 'Expected a single polygon for the Q.' }
$points = foreach ($point in @($figure.StartPoint) + @($figure.Segments[0].Points)) {
    [Drawing.PointF]::new($point.X,$point.Y)
}
if ($SignatureOnly) {
    # One high-resolution wordmark for Avalonia, Windows Installer and the Mac welcome page.
    $bitmap = [Drawing.Bitmap]::new(1500,300,[Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $mint = [Drawing.SolidBrush]::new($brand)
    $fine = [Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml('#304442'),1)
    $line = [Drawing.Pen]::new($mint,1.4)
    $font = [Drawing.Font]::new('Segoe UI Semibold',25,[Drawing.FontStyle]::Regular,[Drawing.GraphicsUnit]::Pixel)
    try {
        $g.SmoothingMode = 'AntiAlias'
        $g.TextRenderingHint = 'AntiAliasGridFit'
        $g.Clear($midnight)
        $g.ScaleTransform(3,3)
        for ($x=286; $x -le 500; $x+=18) {
            for ($y=8; $y -lt 100; $y+=18) { $g.FillEllipse($fine.Brush,$x,$y,1.6,1.6) }
        }
        foreach ($y in -20,0,20,40,60,80,100,120) {
            $offset = [Math]::Max(0,50-$y)
            $g.DrawLines($fine,[Drawing.PointF[]]@(
                [Drawing.PointF]::new((284+$offset),(56+$y-$offset*0.58)),
                [Drawing.PointF]::new(350,(18+$y)), [Drawing.PointF]::new(393,(43+$y)),
                [Drawing.PointF]::new(510,($y-25))))
        }
        $g.DrawLines($line,[Drawing.PointF[]]@([Drawing.PointF]::new(278,100),[Drawing.PointF]::new(350,58),
            [Drawing.PointF]::new(393,83),[Drawing.PointF]::new(474,36)))
        $g.FillEllipse($mint,347,55,6,6)
        $g.FillEllipse($mint,390,80,6,6)
        $g.FillEllipse($mint,471,33,6,6)
        $g.DrawString('QuantumOps',$font,[Drawing.Brushes]::White,78,32)
        $scale=44/$bounds.Height
        $g.TranslateTransform((25-$bounds.X*$scale),(28-$bounds.Y*$scale))
        $g.ScaleTransform($scale,$scale)
        $g.FillPolygon($mint,[Drawing.PointF[]]$points)
        $bitmap.Save("$PSScriptRoot/../src/QuantumOps/Updates/Signature.png",[Drawing.Imaging.ImageFormat]::Png)
    } finally {
        foreach ($item in $font,$line,$fine,$mint,$g,$bitmap) { $item.Dispose() }
    }
    return
}
$sizes = 16,20,24,30,32,36,40,48,60,64,72,80,96,128,256
$renderSizes = if ($WindowsOnly) { $sizes } else { $sizes + @(512,1024) }
$images = @{}
foreach ($size in $renderSizes) {
    $bitmap = [Drawing.Bitmap]::new($size,$size)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'Half'
    # Snap the tile and the two vertical edges of the Q to whole pixels.
    $inset = [Math]::Floor($size/32.0)
    $tileScale = ($size - 2*$inset)/30.0
    $g.TranslateTransform(($inset-$tileScale),($inset-$tileScale))
    $g.ScaleTransform($tileScale,$tileScale)
    $rect = [Drawing.Drawing2D.GraphicsPath]::new()
    $rect.AddArc(1,1,13,13,180,90)
    $rect.AddArc(18,1,13,13,270,90)
    $rect.AddArc(18,18,13,13,0,90)
    $rect.AddArc(1,18,13,13,90,90)
    $rect.CloseFigure()
    $tile = [Drawing.SolidBrush]::new($midnight)
    $mint = [Drawing.SolidBrush]::new($brand)
    $g.FillPath($tile,$rect)
    $g.ResetTransform()
    $padding = if ($size -lt 32) { 0.14 } else { 0.17 }
    $margin = [Math]::Round($size * $padding)
    $scale = ($size - 2*$margin)/$bounds.Width
    $top = ($size - $bounds.Height*$scale)/2
    $g.TranslateTransform(($margin-$bounds.X*$scale),($top-$bounds.Y*$scale))
    $g.ScaleTransform($scale,$scale)
    $g.FillPolygon($mint,[Drawing.PointF[]]$points)
    $stream = [IO.MemoryStream]::new()
    $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $images[$size]=$stream.ToArray()
    foreach ($resource in $stream,$g,$rect,$tile,$mint,$bitmap) { $resource.Dispose() }
}
$ico = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot/../src/QuantumOps/QuantumOps.ico"))
$ico.Write([byte[]](0,0,1,0,$sizes.Count,0))
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $n = $s % 256
    $ico.Write([byte[]]($n,$n,0,0,1,0,32,0))
    $ico.Write([int]$images[$s].Length)
    $ico.Write([int]$offset)
    $offset += $images[$s].Length
}
foreach ($s in $sizes) { $ico.Write([byte[]]$images[$s]) }
$ico.Dispose()
if ($WindowsOnly) { return }
$icns = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot/QuantumOps.icns"))
function Write-IconLength([int]$length) {
    $bytes = [BitConverter]::GetBytes($length)
    [Array]::Reverse($bytes)
    $icns.Write($bytes)
}
$types = @{16='icp4';32='icp5';64='icp6';128='ic07';256='ic08';512='ic09';1024='ic10'}
$total = 8
foreach ($s in $types.Keys) { $total += 8 + $images[$s].Length }
$icns.Write([Text.Encoding]::ASCII.GetBytes('icns'))
Write-IconLength $total
foreach ($s in $types.Keys) {
    $icns.Write([Text.Encoding]::ASCII.GetBytes($types[$s]))
    Write-IconLength ($images[$s].Length+8)
    $icns.Write([byte[]]$images[$s])
}
$icns.Dispose()
