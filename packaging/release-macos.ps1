# Run on a Mac with Xcode tools and identities in the signing user's keychain.
param(
    [Parameter(Mandatory)][string]$ApplicationIdentity,
    [Parameter(Mandatory)][string]$InstallerIdentity,
    [Parameter(Mandatory)][string]$KeychainProfile,
    [ValidateSet('osx-arm64','osx-x64')][string[]]$Targets = @('osx-arm64','osx-x64')
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsMacOS) { throw 'A Mac is required to sign and notarize the installer.' }
. "$PSScriptRoot/PackageNames.ps1"
. "$PSScriptRoot/Signing.ps1"
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content "$root/src/BuildFinch/BuildFinch.csproj" -Raw)).Project.PropertyGroup.Version
$stem = Get-PackageStem $version
$out = (New-Item -ItemType Directory -Force "$root/dist/signed").FullName
foreach ($rid in $Targets) {
    $work = (New-Item -ItemType Directory -Force "$PSScriptRoot/bin/$([guid]::NewGuid())").FullName
    $app = "$work/QuantumOps.app"
    dotnet publish "$root/src/BuildFinch" -c Release -r $rid --self-contained -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "$app/Contents/MacOS"
    New-Item -ItemType Directory "$app/Contents/Resources" | Out-Null
    Copy-Item "$PSScriptRoot/BuildFinch.icns" "$app/Contents/Resources/"
    Move-Item -LiteralPath "$app/Contents/MacOS/QuantumOps-LICENSE.txt" -Destination "$app/Contents/Resources/"
    Move-Item -LiteralPath "$app/Contents/MacOS/DnsClient-LICENSE.txt" -Destination "$app/Contents/Resources/"
    (Get-Content "$PSScriptRoot/Info.plist" -Raw).Replace('@VERSION@',$version) |
        Set-Content "$app/Contents/Info.plist" -Encoding utf8NoBOM
    $pkg = "$work/$stem-$rid.pkg"
    $arch = if ($rid -eq 'osx-arm64') { 'arm64' } else { 'x86_64' }
    New-SignedMacPackage $app $version $pkg $ApplicationIdentity $InstallerIdentity $KeychainProfile -Architecture $arch
    Copy-Item -LiteralPath $pkg -Destination $out
    Get-FileHash "$out/$stem-$rid.pkg"
}
