# Read-only. No enrollment, creation of keys, notarization or package uploads.
param([ValidateSet('Release','Windows','Mac')][string]$Target = 'Release',
    [string]$ApplicationIdentity, [string]$InstallerIdentity, [string]$KeychainProfile,
    [switch]$AllowUnsignedInstallers)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Signing.ps1"
. "$PSScriptRoot/UpdateManifest.ps1"
$failures = [Collections.Generic.List[string]]::new()
function Test-Prerequisite([string]$Name, [scriptblock]$Probe) {
    try { $ready = [bool](& $Probe) } catch { $ready = $false }
    if ($ready) { Write-Output "Ready   $Name" }
    else { Write-Output "Missing $Name"; $failures.Add($Name) }
}
Test-Prerequisite 'PowerShell 7.3 or newer' { $PSVersionTable.PSVersion -ge [version]'7.3' }
Test-Prerequisite '.NET 10 or 11 SDK' { (dotnet --list-sdks) -match '^(10|11)\.' }
if ($Target -eq 'Mac') {
    Test-Prerequisite 'Mac signing host' { $IsMacOS }
    foreach ($command in 'codesign','security','pkgbuild','productbuild','pkgutil','xcrun','spctl') {
        Test-Prerequisite $command { Get-Command $command -CommandType Application }
    }
    Test-Prerequisite 'Matching Developer ID identities with private keys' {
        if ($ApplicationIdentity -cnotmatch '^Developer ID Application: .+ \(([A-Z0-9]{10})\)$') { return $false }
        $team = $Matches[1]
        if ($InstallerIdentity -cnotmatch "^Developer ID Installer: .+ \($team\)$") { return $false }
        $ids = (& security find-identity -v) -join ' '
        $LASTEXITCODE -eq 0 -and $ids.Contains($ApplicationIdentity) -and $ids.Contains($InstallerIdentity)
    }
    Test-Prerequisite 'Notary keychain profile access' {
        if (!$KeychainProfile) { return $false }
        & xcrun notarytool history --keychain-profile $KeychainProfile --output-format json *> $null
        $LASTEXITCODE -eq 0
    }
} else {
    Test-Prerequisite 'Windows packaging host' { $IsWindows }
    Test-Prerequisite 'WiX' { Test-Path "$PSScriptRoot/bin/wix.exe" -PathType Leaf }
    if ($Target -eq 'Release') {
        Test-Prerequisite 'Mac package tools' { Test-Path "$PSScriptRoot/bin/mac/macospkg.exe" -PathType Leaf }
        Test-Prerequisite 'Mac bundle signer' { Test-Path "$PSScriptRoot/bin/sign/apple-codesign-0.29.0-x86_64-pc-windows-msvc/rcodesign.exe" -PathType Leaf }
        Test-Prerequisite 'Original update key matching the app' {
            $signer = Get-UpdateSigner
            $signer.Dispose()
            return $true
        }
        if (!$AllowUnsignedInstallers) {
            Test-Prerequisite 'BUILDFINCH_MAC_TEAM_ID' { $env:BUILDFINCH_MAC_TEAM_ID -cmatch '^[A-Z0-9]{10}$' }
        }
    }
    if (!$AllowUnsignedInstallers -or $Target -eq 'Windows') {
        Test-Prerequisite 'Windows SDK SignTool' { Get-ChildItem "$([Environment]::GetFolderPath('ProgramFilesX86'))/Windows Kits/10/bin/*/x64/signtool.exe" }
        Test-Prerequisite 'BUILDFINCH_WINDOWS_THUMBPRINT and usable private certificate' { Get-WindowsSigningConfig }
    } else { Write-Warning 'Publisher credentials optional for this run. Update signing remains required.' }
}
if ($failures.Count) { throw "Signing prerequisites missing ($($failures.Count)). See packaging/README.md." }
