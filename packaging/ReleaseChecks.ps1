. "$PSScriptRoot/PackageNames.ps1"

function Get-ReleasePublicKey([version]$Version) {
    $name = if ($Version -le [version]'3.5.1') { 'update-public-key.txt' } else { 'actions-public-key.txt' }
    return (Get-Content "$PSScriptRoot/../src/BuildFinch/Updates/$name" -Raw).Trim()
}

function Get-WindowsPublisher([string]$Path, [switch]$AllowUnsignedInstallers) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -eq 'NotSigned' -and !$signature.SignerCertificate -and $AllowUnsignedInstallers) { return }
    if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
        !$signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $env:BUILDFINCH_WINDOWS_THUMBPRINT) {
        throw 'Missing, invalid, untimestamped or unexpected Windows publisher.'
    }
    return $signature.SignerCertificate.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256)
}

function Get-MacPublisher([string]$Path, [switch]$AllowUnsignedInstallers) {
    $tool = Join-Path $PSScriptRoot 'bin/mac/macospkg.exe'
    $info = (& $tool info $Path) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect Mac package.' }
    if ($AllowUnsignedInstallers -and $info -match '(?m)^Signature:\s+none\s*$') { return }
    $team = $env:BUILDFINCH_MAC_TEAM_ID
    if ($team -cnotmatch '^[A-Z0-9]{10}$') { throw 'Set BUILDFINCH_MAC_TEAM_ID for signed Mac packages.' }
    & $tool verify --team-id $team --require-developer-id --require-stapled --online $Path | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Mac package signature or notarization failed.' }
    return $team
}

function Get-ReleasePublishers([string]$Directory, [string]$Version, [switch]$AllowUnsignedInstallers) {
    $prefix = Join-Path $Directory "$(Get-PackageStem $Version)"
    $pins = @{}
    $pins['win-x64'] = Get-WindowsPublisher "$prefix-win-x64.msi" -AllowUnsignedInstallers:$AllowUnsignedInstallers
    foreach ($rid in 'osx-arm64','osx-x64') {
        $pins[$rid] = Get-MacPublisher "$prefix-$rid.pkg" -AllowUnsignedInstallers:$AllowUnsignedInstallers
    }
    if ($pins['osx-arm64'] -cne $pins['osx-x64']) { throw 'Mac installer publishers differ.' }
    if ($AllowUnsignedInstallers -and $pins.Values -contains $null) {
        Write-Warning 'Unsigned OS installers permitted for this release. The update manifest must still be signed.'
    }
    return $pins
}

function Assert-ReleaseFiles([string]$Directory, [string]$Version, [string]$PublicKey, [hashtable]$Pins) {
    $targets = [ordered]@{'win-x64'='msi';'osx-arm64'='pkg';'osx-x64'='pkg';'linux-x64'='tar.gz'}
    $expected = @('updates.json','updates.json.sig','SHA256SUMS.txt','SHA256SUMS.txt.sig')
    foreach ($rid in $targets.Keys) { $expected += "$(Get-PackageStem $Version)-$rid.$($targets[$rid])" }
    $portable = Get-PortableNames $Version
    $expected += $portable
    $items = @(Get-ChildItem -Force -LiteralPath $Directory)
    if ($items.Count -ne $expected.Count -or ($items | Where-Object { $_.PSIsContainer -or $_.LinkType -or $_.Name -cnotin $expected })) {
        throw 'Expected only the twelve regular release files.'
    }
    $manifest = [IO.File]::ReadAllBytes((Join-Path $Directory 'updates.json'))
    $signature = [IO.File]::ReadAllBytes((Join-Path $Directory 'updates.json.sig'))
    $key = [Security.Cryptography.ECDsa]::Create()
    try {
        $bytes = [Convert]::FromBase64String($PublicKey)
        $n = 0
        $key.ImportSubjectPublicKeyInfo($bytes, [ref]$n)
        if ($n -ne $bytes.Length -or $key.KeySize -ne 256 -or $signature.Length -ne 64 -or
            $manifest.Length -gt 16384 -or !$key.VerifyData($manifest,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256)) {
            throw 'Invalid release manifest signature.'
        }
        $checks = [IO.File]::ReadAllBytes("$Directory/SHA256SUMS.txt")
        $checksSignature = [IO.File]::ReadAllBytes("$Directory/SHA256SUMS.txt.sig")
        if (!$key.VerifyData($checks, $checksSignature, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)) {
            throw 'Invalid checksum signature.'
        }
    } finally { $key.Dispose() }
    $listing = [Text.Encoding]::UTF8.GetString($manifest) | ConvertFrom-Json
    if ($listing.product -cne 'BuildFinch' -or $listing.version -cne $Version -or
        $listing.targets.Count -ne 4 -or $listing.files.Count -ne 4) { throw 'Invalid release metadata.' }
    $lines = [Text.Encoding]::ASCII.GetString($checks).TrimEnd("`n").Split("`n")
    if ($lines.Count -ne 8) { throw 'Incomplete checksum list.' }
    foreach ($name in $portable) {
        $file = Get-Item -LiteralPath (Join-Path $Directory $name)
        $digest = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        if ($file.Length -le 0 -or $file.Length -gt 512MB -or "$digest  $name" -cnotin $lines) {
            throw "Invalid signed download for $name."
        }
    }
    foreach ($rid in $targets.Keys) {
        $name = "$(Get-PackageStem $Version)-$rid.$($targets[$rid])"
        $entry = @($listing.files | Where-Object platform -CEQ $rid)
        $file = Get-Item -LiteralPath (Join-Path $Directory $name)
        $digest = (Get-FileHash -LiteralPath $file.FullName).Hash
        if ($rid -cnotin $listing.targets -or $entry.Count -ne 1 -or $entry[0].name -cne $name -or
            $entry[0].publisher -cne $Pins[$rid] -or $entry[0].sha256 -ne $digest -or
            $file.Length -le 0 -or $file.Length -gt 512MB -or $entry[0].size -ne $file.Length -or
            "$digest  $name" -cnotin $lines) { throw "Invalid release file or publisher for $rid." }
    }
}

function Get-VerifiedStorePackage([string]$Path, [string]$Version, [string]$Sha256) {
    if (!$Path -or !(Test-Path -LiteralPath $Path -PathType Leaf)) { throw 'Missing Store MSIX.' }
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.LinkType -or $file.Name -cne "$(Get-PackageStem $Version)-win-x64.msix" -or $file.Length -le 0 -or
        $Sha256 -notmatch '^[0-9a-f]{64}$' -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $Sha256) {
        throw 'Unexpected Store MSIX name, size or SHA-256.'
    }
    return $file
}

function Assert-ReleaseDraft($Draft, [string]$Version, [string]$Directory, [string]$StorePackage, [string]$StoreSha256) {
    $store = Get-VerifiedStorePackage $StorePackage $Version $StoreSha256
    $files = @(Get-ChildItem -Force -LiteralPath $Directory) + $store
    if ($Draft.draft -isnot [bool] -or !$Draft.draft -or $Draft.prerelease -isnot [bool] -or
        $Draft.prerelease -or $Draft.tag_name -cne $Version -or $files.Count -ne 13 -or $Draft.assets.Count -ne 13) {
        throw 'Expected a matching stable draft with thirteen assets.'
    }
    foreach ($file in $files) {
        $assets = @($Draft.assets | Where-Object name -CEQ $file.Name)
        if ($assets.Count -ne 1 -or $assets[0].state -ne 'uploaded' -or $assets[0].size -ne $file.Length -or
            $assets[0].digest -ne "sha256:$((Get-FileHash -LiteralPath $file.FullName).Hash)") {
            throw "Draft does not match $($file.Name)."
        }
    }
}
