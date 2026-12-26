# Draw the same Q mark used by the Avalonia header at each native icon size.
param([switch]$WindowsOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing,PresentationCore
$source = Get-Content "$PSScriptRoot/../src/QuantumOps/MainWindow.cs" -Raw
if ($source -notmatch 'const string LogoPath\s*=\s*"([^"]+)"') { throw 'Missing desktop LogoPath.' }
$logo = [Windows.Media.Geometry]::Parse($Matches[1]).GetFlattenedPathGeometry()
$bounds = $logo.Bounds
$figure = $logo.Figures[0]
if ($logo.Figures.Count -ne 1 -or !$figure.IsClosed -or $figure.Segments.Count -ne 1 -or
    $figure.Segments[0] -isnot [Windows.Media.PolyLineSegment]) { throw 'Expected a single polygon for the Q.' }
$points = foreach ($point in @($figure.StartPoint) + @($figure.Segments[0].Points)) {
    [Drawing.PointF]::new($point.X,$point.Y)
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
    $navy = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#15233B'))
    $mint = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#68DFCE'))
    $g.FillPath($navy,$rect)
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
    foreach ($resource in $stream,$g,$rect,$navy,$mint,$bitmap) { $resource.Dispose() }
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
