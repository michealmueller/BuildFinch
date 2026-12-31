# Render the desktop finch at each native icon size.
param([switch]$WindowsOnly, [switch]$SignatureOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing,PresentationCore
$source = Get-Content "$PSScriptRoot/../src/BuildFinch/Sidebar.cs" -Raw
function Get-FinchPath([string]$Name) {
    if ($source -notmatch "const string $Name\s*=\s*""([^""]+)""") { throw "Missing $Name." }
    $Matches[1]
}
function Get-FinchPoints([string]$Data) {
    $figure = [Windows.Media.Geometry]::Parse($Data).GetFlattenedPathGeometry().Figures[0]
    foreach ($point in @($figure.StartPoint) + @($figure.Segments[0].Points)) {
        [Drawing.PointF]::new($point.X,$point.Y)
    }
}
$body = Get-FinchPath FinchBody
$wing = Get-FinchPath FinchWing
$check = Get-FinchPath FinchCheck
$bodyPoints = [Drawing.PointF[]](Get-FinchPoints $body)
$wingPoints = [Drawing.PointF[]](Get-FinchPoints $wing)
$checkPoints = [Drawing.PointF[]](Get-FinchPoints $check)
$brand = [Drawing.ColorTranslator]::FromHtml('#60F0CB')
$midnight = [Drawing.ColorTranslator]::FromHtml('#050C0D')
function Draw-Finch([Drawing.Graphics]$Graphics, [Drawing.Brush]$Brush, [int]$Size) {
    $teal = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#00C5B2'))
    $pen = [Drawing.Pen]::new($midnight, $(if ($Size -le 24) { 32 } else { 21 }))
    try {
        $pen.StartCap = $pen.EndCap = $pen.LineJoin = 'Round'
        $Graphics.FillPolygon($Brush,$bodyPoints)
        if ($Size -gt 24) { $Graphics.FillPolygon($teal,$wingPoints) }
        $Graphics.FillEllipse($pen.Brush,248,31,22,22)
        $Graphics.DrawLines($pen,$checkPoints)
    } finally { $teal.Dispose(); $pen.Dispose() }
}
if (!$SignatureOnly -and !$WindowsOnly) {
    $svg = @"
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 324 270">
  <path fill="#60F0CB" d="$body"/>
  <path fill="#00C5B2" d="$wing"/>
  <circle cx="259" cy="42" r="11" fill="#041213"/>
  <path d="$check" fill="none" stroke="#041213" stroke-width="21" stroke-linecap="round" stroke-linejoin="round"/>
</svg>
"@
    $svg | Set-Content "$PSScriptRoot/../pages/assets/finch.svg" -Encoding utf8
    $svg.Replace('0 0 324 270', '0 -27 324 324') | Set-Content "$PSScriptRoot/BuildFinch.svg" -Encoding utf8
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
        $g.DrawString('Build',$font,[Drawing.Brushes]::White,78,32)
        $g.DrawString('Finch',$font,$mint,136,32)
        $g.TranslateTransform(23,28)
        $g.ScaleTransform((52/324),(52/324))
        Draw-Finch $g $mint 52
        $bitmap.Save("$PSScriptRoot/../src/BuildFinch/Updates/Signature.png",[Drawing.Imaging.ImageFormat]::Png)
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
    # Snap the tile to whole pixels.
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
    $padding = if ($size -lt 32) { 0.07 } else { 0.12 }
    $margin = [Math]::Round($size * $padding)
    $scale = ($size - 2*$margin)/324
    $g.TranslateTransform($margin,(($size - 270*$scale)/2))
    $g.ScaleTransform($scale,$scale)
    Draw-Finch $g $mint $size
    $stream = [IO.MemoryStream]::new()
    $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $images[$size]=$stream.ToArray()
    foreach ($resource in $stream,$g,$rect,$tile,$mint,$bitmap) { $resource.Dispose() }
}
$ico = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot/../src/BuildFinch/BuildFinch.ico"))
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
$icns = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot/BuildFinch.icns"))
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
