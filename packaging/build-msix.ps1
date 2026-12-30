#Requires -Version 7.3
param(
    [Parameter(Mandatory)][string]$IdentityName,
    [Parameter(Mandatory)][string]$Publisher,
    [Parameter(Mandatory)][string]$PublisherDisplayName,
    [switch]$TestOnly
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/PackageNames.ps1"
. "$PSScriptRoot/StorePackage.ps1"
if ([string]::IsNullOrWhiteSpace($IdentityName) -or [string]::IsNullOrWhiteSpace($PublisherDisplayName) -or
    $Publisher -notmatch '^CN=\S' -or (!$TestOnly -and $IdentityName -eq 'Example.BuildFinch')) {
    throw 'Set all three Microsoft Store identity variables. Sample identities are for -TestOnly builds.'
}
$root = Split-Path $PSScriptRoot
$project = "$root/src/BuildFinch/BuildFinch.csproj"
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
$stem = Get-PackageStem $version
$kits = [Environment]::GetFolderPath('ProgramFilesX86')
$sdk = Get-ChildItem "$kits\Windows Kits\10\bin\10.*\x64\makeappx.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'Install the Windows SDK with x64 MakeAppx.exe.' }

$work = New-Item -ItemType Directory -Path "$root/dist/store/$([guid]::NewGuid())" -Force
$layout = "$work/layout"
$package = "$work/$stem-win-x64.msix"
try {
    dotnet publish $project -c Release -r win-x64 --self-contained --artifacts-path "$work/build" -p:StoreBuild=true -p:DebugType=None -p:DebugSymbols=false --source https://api.nuget.org/v3/index.json -o $layout
    $manifest = [xml](Get-Content "$PSScriptRoot/AppxManifest.xml" -Raw)
    $manifest.Package.Identity.Name = $IdentityName
    $manifest.Package.Identity.Publisher = $Publisher
    $manifest.Package.Identity.Version = "$version.0"
    $manifest.Package.Properties.PublisherDisplayName = $PublisherDisplayName
    $manifest.Save("$layout/AppxManifest.xml")

    Add-Type -AssemblyName System.Drawing
    $assets = New-Item -ItemType Directory -Path "$layout/Assets"
    $icon = [Drawing.Icon]::new("$root/src/BuildFinch/BuildFinch.ico", 256, 256)
    $source = $icon.ToBitmap()
    try {
        foreach ($size in 44, 50, 150) {
            $name = if ($size -eq 50) { 'StoreLogo' } else { "Square$($size)x$($size)Logo" }
            $image = [Drawing.Bitmap]::new($source, $size, $size)
            try { $image.Save("$assets/$name.png", [Drawing.Imaging.ImageFormat]::Png) }
            finally { $image.Dispose() }
        }
    } finally { $source.Dispose(); $icon.Dispose() }

    & $sdk.FullName pack /d $layout /p $package /o
    & $sdk.FullName unpack /p $package /d "$work/check" /o
    Assert-StoreLayout "$work/check" $version $IdentityName $Publisher $PublisherDisplayName
    if (!$TestOnly) {
        Move-Item -LiteralPath $package -Destination "$root/dist/store/$stem-win-x64.msix" -Force
    }
} finally {
    $expected = (Resolve-Path -LiteralPath "$root/dist/store").Path
    $actual = (Resolve-Path -LiteralPath $work.FullName).Path
    if ([IO.Path]::GetDirectoryName($actual) -ne $expected -or $work.LinkType -or $work.Name -notmatch '^[0-9a-f-]{36}$') { throw 'Unexpected staging path' }
    Remove-Item -LiteralPath $actual -Recurse -Force
}
