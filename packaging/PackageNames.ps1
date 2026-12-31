function Test-CompatibleRelease([version]$Version) {
    return $Version -ge [version]'3.10.2'
}

# These downloads belong to the signed checksum list only. Match the portable job's digest order.
function Get-PortableNames([string]$Version) {
    $stem = Get-PackageStem $Version
    return @("$stem-x86_64.AppImage", "$stem-x86_64.AppImage.zsync", "$stem-linux-x64.flatpak", "$stem.cdx.json")
}

# Published manifests bind each version to one exact set of filenames.
function Get-PackageStem([string]$Version) {
    if ($Version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or ([version]$Version).ToString() -cne $Version) {
        throw 'Expected a stable three-part version.'
    }
    return "BuildFinch-$Version"
}
