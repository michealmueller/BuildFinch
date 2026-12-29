function Test-CompatibleRelease([version]$Version) {
    return $Version -gt [version]'3.10.1'
}

# Published manifests bind each version to one exact set of filenames.
function Get-PackageStem([string]$Version) {
    if ($Version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or ([version]$Version).ToString() -cne $Version) {
        throw 'Expected a stable three-part version.'
    }
    return "BuildFinch-$Version"
}
