# Published manifests bind each version to one exact set of filenames.
function Get-PackageStem([string]$Version) {
    if ($Version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or ([version]$Version).ToString() -cne $Version) {
        throw 'Expected a stable three-part version.'
    }
    if ([version]$Version -le [version]'3.10.0') { return "QuantumOps-$Version" }
    return "BuildFinch-$Version"
}
