. "$PSScriptRoot/PackageNames.ps1"

# The public key is embedded in the app. Never export the private key.
function Get-UpdateSigner([switch]$Initialize) {
    if (!$IsWindows) { throw 'Use the Windows release account for manifest signing.' }
    $name = 'org.quantumops.desktop.updates.v1'
    $public = Join-Path $PSScriptRoot '../src/BuildFinch/Updates/update-public-key.txt'
    $provider = [Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
    if (![Security.Cryptography.CngKey]::Exists($name, $provider)) {
        if (!$Initialize -or (Test-Path -LiteralPath $public)) { throw 'Original update signing key unavailable. Do not replace the pinned key.' }
        $options = [Security.Cryptography.CngKeyCreationParameters]::new()
        $options.Provider = $provider
        $options.ExportPolicy = [Security.Cryptography.CngExportPolicies]::None
        $options.KeyUsage = [Security.Cryptography.CngKeyUsages]::Signing
        $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, $name, $options)
    } else { $key = [Security.Cryptography.CngKey]::Open($name, $provider) }
    try {
        if ($key.ExportPolicy -ne [Security.Cryptography.CngExportPolicies]::None -or $key.KeySize -ne 256) {
            throw 'Unexpected update key policy.'
        }
        $signer = [Security.Cryptography.ECDsaCng]::new($key)
        $encoded = [Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
        if ($Initialize -and !(Test-Path -LiteralPath $public)) {
            New-Item -ItemType Directory -Force (Split-Path $public) | Out-Null
            Set-Content -LiteralPath $public -Value $encoded -Encoding ascii -NoNewline
        }
        if ((Get-Content -Raw -LiteralPath $public).Trim() -cne $encoded) {
            $signer.Dispose()
            throw 'The Windows signer does not match the embedded public key.'
        }
        return $signer
    } finally { $key.Dispose() }
}

function New-ManifestBytes([string]$Directory, [string]$Version, [hashtable]$Pins) {
    $files = foreach ($platform in 'win-x64','osx-arm64','osx-x64','linux-x64') {
        $extension = if ($platform -eq 'win-x64') { 'msi' } elseif ($platform -eq 'linux-x64') { 'tar.gz' } else { 'pkg' }
        $file = Get-Item -LiteralPath "$Directory/$(Get-PackageStem $Version)-$platform.$extension"
        $entry = [ordered]@{ platform = $platform; name = $file.Name; size = $file.Length; sha256 = (Get-FileHash -LiteralPath $file.FullName).Hash }
        if ($Pins -and $Pins[$platform]) { $entry.publisher = $Pins[$platform] }
        $entry
    }
    $listing = [ordered]@{ product = 'QuantumOps'; version = $Version; targets = @($files.platform); files = @($files) }
    return ,([Text.Encoding]::UTF8.GetBytes(($listing | ConvertTo-Json -Depth 5)))
}

function Write-UpdateManifest([string]$Directory, [string]$Version, [switch]$SignUpdates, [hashtable]$Pins) {
    if ($SignUpdates -and [version]$Version -gt [version]'3.5.1') { throw 'Use the GitHub signing workflow after 3.5.1.' }
    if ($SignUpdates -and !$Pins) { throw 'Verify publisher status before signing.' }
    $bytes = New-ManifestBytes $Directory $Version $Pins
    $signaturePath = "$Directory/updates.json.sig"
    if ($SignUpdates) {
        $signer = Get-UpdateSigner
        try {
            $signature = $signer.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256)
            if ($signature.Length -ne 64 -or !$signer.VerifyData($bytes, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256)) {
                throw 'Update signature verification failed.'
            }
            [IO.File]::WriteAllBytes($signaturePath, $signature)
        } finally { $signer.Dispose() }
    } elseif (Test-Path -LiteralPath $signaturePath) { throw 'Choose a new output folder or sign the update manifest.' }
    [IO.File]::WriteAllBytes("$Directory/updates.json", $bytes)
}
