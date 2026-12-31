# Run only on a fresh signing runner. Never execute files downloaded from the build.
param([Parameter(Mandatory)][string]$Directory, [string]$PortableHashes)
$ErrorActionPreference = 'Stop'
$secret = $env:BUILDFINCH_UPDATE_SIGNING_KEY
$env:BUILDFINCH_UPDATE_SIGNING_KEY = $null
if (!$secret) { throw 'The signing environment secret is unavailable.' }
. "$PSScriptRoot/Pipeline.ps1"
$version = ([xml](Get-Content "$PSScriptRoot/../src/BuildFinch/BuildFinch.csproj" -Raw)).Project.PropertyGroup.Version
$pin = Get-ReleasePublicKey '3.5.2'
if ($version -eq '3.5.1') {
    Assert-BuildArtifact $Directory $version
    # Check the next key before shipping the transition, without signing this release with it.
    New-PipelineSignature ([Text.Encoding]::UTF8.GetBytes('BuildFinch key readiness')) $pin $secret | Out-Null
    Write-Output 'Hosted key matches. The transition needs the original local signature.'
    return
}
if ([version]$version -lt [version]'3.5.1') { throw 'Unexpected version.' }
$verified = Assert-BuildArtifact $Directory $version -ForSigning -PortableHashes $PortableHashes
$manifestSignature = New-PipelineSignature $verified.Manifest $pin $secret
$checksumSignature = New-PipelineSignature $verified.Checksums $pin $secret -Format Rfc3279DerSequence
[IO.File]::WriteAllBytes("$Directory/SHA256SUMS.txt", $verified.Checksums)
[IO.File]::WriteAllBytes("$Directory/updates.json.sig", $manifestSignature)
[IO.File]::WriteAllBytes("$Directory/SHA256SUMS.txt.sig", $checksumSignature)
Assert-ReleaseFiles $Directory $version $pin @{}
Write-Output "Verified signed manifest and checksums for $version."
