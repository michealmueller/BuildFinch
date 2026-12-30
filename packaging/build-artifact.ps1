# Verify the four runner outputs or build them locally for a single-runner rehearsal.
param([Parameter(Mandatory)][string]$Before, [hashtable]$PackageHashes)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$fromRunners = $PSBoundParameters.ContainsKey('PackageHashes')
. "$PSScriptRoot/Pipeline.ps1"
$project = 'src/BuildFinch/BuildFinch.csproj'
$current = ([xml](Get-Content $project -Raw)).Project.PropertyGroup
$mode = Get-ReleaseMode $current.Version $Before $current.PreviousRelease
if ($fromRunners) {
    $stage = (Resolve-Path -LiteralPath 'dist/incoming').Path
    Assert-StandalonePackages $stage $current.Version $PackageHashes
} else {
    $stage = (New-Item -ItemType Directory -Path "packaging/bin/artifact-$([guid]::NewGuid())").FullName
}
$artifact = (New-Item -ItemType Directory -Path 'dist/artifact').FullName
$verify = @{OutputDirectory=$stage}
if ($mode -ne 'build') {
    Get-PreviousPackages $stage $current.PreviousRelease
    if (Test-CompatibleRelease $current.PreviousRelease) { $verify.UpgradeFrom = $current.PreviousRelease }
    $verify.CheckPublishers = $true
    $verify.AllowUnsignedInstallers = $true
}
if (!$fromRunners) { Invoke-ParallelPackageBuild -OutputDirectory $stage }
& "$PSScriptRoot/verify.ps1" @verify
foreach ($name in ((Get-PackageNames $current.Version) + @('SHA256SUMS.txt','updates.json'))) {
    Copy-Item -LiteralPath "$stage/$name" -Destination $artifact
}
Assert-BuildArtifact $artifact $current.Version
if ($env:GITHUB_OUTPUT) { "mode=$mode" >> $env:GITHUB_OUTPUT }
Write-Output "Verified $($current.Version) for $mode."
