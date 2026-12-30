# Run from PowerShell 7 on Windows after bootstrap.ps1.
param([ValidateSet('win-x64','osx-arm64','osx-x64','linux-x64')][string[]]$Targets = @('win-x64','osx-arm64','osx-x64','linux-x64'),
      [switch]$SignWindows,
      [string]$OutputDirectory = 'dist')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:DOTNET_ROLL_FORWARD='Major'
$env:DOTNET_ROOT="$env:ProgramFiles\dotnet"
$env:Path="$env:DOTNET_ROOT;$env:Path"
. "$PSScriptRoot/PackageNames.ps1"
. "$PSScriptRoot/Signing.ps1"
if ($SignWindows) {
    if ($Targets.Count -ne 1 -or $Targets[0] -ne 'win-x64') { throw 'Use -SignWindows with -Targets win-x64.' }
    $config = Get-WindowsSigningConfig
}
$tools = Join-Path $PSScriptRoot 'bin'
$mac = "$tools/mac/macospkg.exe"
$sign = "$tools/sign/apple-codesign-0.29.0-x86_64-pc-windows-msvc/rcodesign.exe"
Push-Location (Split-Path $PSScriptRoot)
try {
    $version = ([xml](Get-Content src/BuildFinch/BuildFinch.csproj -Raw)).Project.PropertyGroup.Version
    $stem = Get-PackageStem $version
    $out = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
    $work = (New-Item -ItemType Directory -Path (Join-Path $tools ([guid]::NewGuid().ToString('N')))).FullName
    foreach ($rid in $Targets) {
        $root = "$work/$rid"
        $app = "$root/BuildFinch.app"
        $publish = if ($rid -notlike 'osx-*') { "$root/publish" } else { "$app/Contents/MacOS" }
        $single = if ($rid -eq 'win-x64') { 'false' } else { 'true' }
        # Concurrent publishes must not share obj/project.assets.json or generated assemblies.
        dotnet publish src/BuildFinch/BuildFinch.csproj -c Release -r $rid --self-contained --artifacts-path "$work/build" `
            "-p:PublishSingleFile=$single" -p:DebugType=None -p:DebugSymbols=false --source https://api.nuget.org/v3/index.json -o $publish
        if ($rid -eq 'win-x64') {
            $source = (Resolve-Path $publish).Path
            if ($SignWindows) {
                Set-WindowsSignature "$source/BuildFinch.dll" $config
                Set-WindowsSignature "$source/BuildFinch.exe" $config
            }
            $msi = "$work/$stem-win-x64.msi"
            $banner = "$work/Signature.bmp"
            Export-SetupBanner $banner
            $ui = "$tools/ui-5.0.2/wixext5/WixToolset.UI.wixext.dll"
            & "$tools/wix.exe" build packaging/BuildFinch.wxs -arch x64 -ext $ui -d "Publish=$source" -d "Version=$version" -d "Banner=$banner" -pdbtype none -out $msi
            if ($SignWindows) {
                Set-WindowsSignature $msi $config
                $out = (New-Item -ItemType Directory -Force "$out/signed").FullName
            }
            Copy-Item -LiteralPath $msi -Destination $out
            Get-FileHash "$out/$stem-win-x64.msi"
            continue
        }
        if ($rid -eq 'linux-x64') {
            $file = [IO.File]::Create("$out/$stem-linux-x64.tar.gz")
            $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::Optimal)
            $writer = [System.Formats.Tar.TarWriter]::new($gzip)
            try {
                foreach ($item in Get-ChildItem -LiteralPath $publish -File -Recurse) {
                    $name = [IO.Path]::GetRelativePath($publish, $item.FullName).Replace('\','/')
                    $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, "BuildFinch/$name")
                    # Keep the Linux executable bit even when packaging on Windows.
                    $entry.Mode = if ($name -in 'BuildFinch','createdump') { [IO.UnixFileMode]493 } else { [IO.UnixFileMode]420 }
                    $entry.DataStream = $item.OpenRead()
                    try { $writer.WriteEntry($entry) } finally { $entry.DataStream.Dispose() }
                }
            } finally { $writer.Dispose() }
            continue
        }
        $arch = if ($rid -eq 'osx-arm64') { 'arm64' } else { 'x86_64' }
        New-Item -ItemType Directory -Force "$app/Contents/Resources" | Out-Null
        Copy-Item packaging/BuildFinch.icns "$app/Contents/Resources/"
        Move-Item -LiteralPath "$publish/BuildFinch-LICENSE.txt" -Destination "$app/Contents/Resources/"
        Move-Item -LiteralPath "$publish/DnsClient-LICENSE.txt" -Destination "$app/Contents/Resources/"
        (Get-Content packaging/Info.plist -Raw).Replace('@VERSION@',$version) | Set-Content "$app/Contents/Info.plist" -Encoding utf8NoBOM
        & $sign sign $app
        $component = "$work/BuildFinch-$arch.pkg"
        & $mac build $root $component --identifier org.buildfinch.desktop --install-location /Applications --version $version --scripts "$PSScriptRoot/macos" --executable '/Contents/MacOS/(BuildFinch|createdump|[^/]+\.dylib)$'
        $distribution = "$work/$arch.xml"
        & $mac product $distribution --synthesize --package $component --title "BuildFinch $version" --version $version --identifier org.buildfinch.desktop --min-os-version 15.0
        Set-MacPresentation $distribution $version $arch
        & $mac product "$out/$stem-$rid.pkg" --distribution $distribution --package-path $work --resources "$work/Resources"
    }
} finally { Pop-Location }
