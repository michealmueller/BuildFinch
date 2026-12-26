# Run only on a fresh signing runner. Never execute files downloaded from the build.
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$secret = $env:QUANTUMOPS_UPDATE_SIGNING_KEY
$env:QUANTUMOPS_UPDATE_SIGNING_KEY = $null
if (!$secret) { throw 'The signing environment secret is unavailable.' }
. "$PSScriptRoot/Pipeline.ps1"
$version = ([xml](Get-Content "$PSScriptRoot/../src/QuantumOps/QuantumOps.csproj" -Raw)).Project.PropertyGroup.Version
Assert-BuildArtifact $Directory $version
$pin = Get-ReleasePublicKey '3.5.2'
if ($version -eq '3.5.1') {
    # Check the next key before shipping the transition, without signing this release with it.
    New-PipelineSignature ([Text.Encoding]::UTF8.GetBytes('QuantumOps key readiness')) $pin $secret | Out-Null
    Write-Output 'Hosted key matches. The transition needs the original local signature.'
    return
}
if ([version]$version -lt [version]'3.5.1') { throw 'Unexpected version.' }
$manifest = Join-Path $Directory 'updates.json'
$signature = New-PipelineSignature ([IO.File]::ReadAllBytes($manifest)) $pin $secret
[IO.File]::WriteAllBytes("$manifest.sig", $signature)
Assert-ReleaseFiles $Directory $version $pin @{}
Write-Output "Verified signed manifest for $version."
