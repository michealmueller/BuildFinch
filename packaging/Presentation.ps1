# The same checked-in wordmark is used on every host. No system font is required to package it.
$signatureImage = "$PSScriptRoot/../src/BuildFinch/Updates/Signature.png"

function Export-SetupBanner([string]$Path) {
    Add-Type -AssemblyName System.Drawing
    $image = [Drawing.Bitmap]::FromFile($signatureImage)
    try {
        $bitmap = $image.Clone([Drawing.Rectangle]::new(0,0,$image.Width,$image.Height), [Drawing.Imaging.PixelFormat]::Format24bppRgb)
        try { $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Bmp) } finally { $bitmap.Dispose() }
    } finally { $image.Dispose() }
}

function Set-MacPresentation([string]$Distribution, [string]$Version, [string]$Architecture) {
    $resources = (New-Item -ItemType Directory -Force (Join-Path (Split-Path $Distribution) 'Resources')).FullName
    $image = [Convert]::ToHexString([IO.File]::ReadAllBytes($signatureImage))
    $welcome = @"
{\rtf1\ansi{\fonttbl{\f0 Helvetica;}}
{\pict\pngblip\picw1500\pich300\picwgoal6800\pichgoal1360 $image}\par
\pard\sb260\sa160\f0\fs34\b Install BuildFinch $Version\b0\par
\fs26 This installer places BuildFinch (QuantumOps.app) in Applications. Your projects and preferences stay on this Mac.\par
Close BuildFinch or QuantumOps before continuing. The app will reopen after installation.\par}
"@
    [IO.File]::WriteAllText("$resources/Welcome.rtf",$welcome)
    $xml = [xml](Get-Content -LiteralPath $Distribution -Raw)
    $root = $xml.DocumentElement
    if ($Architecture) {
        $options = $root.SelectSingleNode('options')
        if (!$options) { $options = $root.PrependChild($xml.CreateElement('options')) }
        $options.SetAttribute('hostArchitectures',$Architecture)
        if (!$root.SelectSingleNode('volume-check')) {
            $volume = $root.AppendChild($xml.CreateElement('volume-check'))
            $allowed = $volume.AppendChild($xml.CreateElement('allowed-os-versions'))
            $allowed.AppendChild($xml.CreateElement('os-version')).SetAttribute('min','15.0')
        }
    }
    $title = $root.SelectSingleNode('title')
    if (!$title) { $title = $root.PrependChild($xml.CreateElement('title')) }
    $title.InnerText = "BuildFinch $Version"
    $page = $xml.CreateElement('welcome')
    $page.SetAttribute('file','Welcome.rtf')
    [void]$root.InsertAfter($page,$title)
    $xml.Save($Distribution)
}
