#Requires -Version 7.3
# Local checks for a version bump. Add affected desktop tests to the same build.
param([string]$AdditionalFilter)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$filters = @(
    'FullyQualifiedName~UpdatesArePlatformSpecific'
    'FullyQualifiedName~StableReleaseUsesPinnedEndpoint'
    'FullyQualifiedName~AboutShows'
    'FullyQualifiedName~AboutReportsActualVersion'
    'FullyQualifiedName~AutomaticUpdateEnablingDownloadsFetchesAvailablePackageOnce'
    'FullyQualifiedName~SidebarGroupsEveryPage'
)
if ($AdditionalFilter) { $filters += "($AdditionalFilter)" }
Push-Location (Split-Path $PSScriptRoot)
try {
    dotnet test tests/BuildFinch.Tests -c Release --filter ($filters -join '|')
    node --test tests/site.test.mjs
} finally { Pop-Location }
