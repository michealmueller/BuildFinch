# Validate the manifest from the unpacked MSIX, not just the input template.
function Assert-StoreLayout(
    [string]$Layout, [string]$Version, [string]$IdentityName,
    [string]$Publisher, [string]$PublisherDisplayName
) {
    $actual = [xml](Get-Content -LiteralPath "$Layout/AppxManifest.xml" -Raw)
    $identity = $actual.Package.Identity
    $app = $actual.Package.Applications.Application
    if ($identity.Name -cne $IdentityName -or $identity.Publisher -cne $Publisher -or
        $identity.Version -cne "$Version.0" -or $identity.ProcessorArchitecture -cne 'x64' -or
        $actual.Package.Properties.PublisherDisplayName -cne $PublisherDisplayName) {
        throw 'MSIX identity mismatch.'
    }
    if ($actual.Package.Properties.DisplayName -cne 'BuildFinch' -or $app.VisualElements.DisplayName -cne 'BuildFinch' -or
        $app.Id -cne 'QuantumOps' -or $app.Executable -cne 'QuantumOps.exe' -or $app.EntryPoint -cne 'Windows.FullTrustApplication' -or
        $actual.Package.Capabilities.Capability.Name -cne 'runFullTrust') {
        throw 'Unexpected MSIX app or capabilities.'
    }
    $config = Get-Content -LiteralPath "$Layout/QuantumOps.runtimeconfig.json" -Raw | ConvertFrom-Json
    $store = $config.runtimeOptions.configProperties.'QuantumOps.Store'
    if ($store -isnot [bool] -or !$store) { throw 'Store update mode missing.' }
    foreach ($file in 'QuantumOps.exe','QuantumOps.dll','coreclr.dll','QuantumOps-LICENSE.txt',
        'Assets/StoreLogo.png','Assets/Square44x44Logo.png','Assets/Square150x150Logo.png') {
        if ((Get-Item -LiteralPath "$Layout/$file").Length -eq 0) { throw "Empty MSIX file $file" }
    }
}
