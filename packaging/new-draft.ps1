# Creates or resumes a draft for this exact commit. There is no publish operation here.
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/Pipeline.ps1"
if (!$env:GH_TOKEN) { throw 'A GitHub release token is required.' }
$headers = @{Authorization="Bearer $env:GH_TOKEN"; 'User-Agent'='BuildFinch-Release'}
$api = 'https://api.github.com/repos/michealmueller/BuildFinch'
function Read-GitHub([string]$Path) {
    Invoke-RestMethod -Uri "$api/$Path" -Headers $headers -MaximumRedirection 0
}
function Add-GitHub([string]$Path, [hashtable]$Body) {
    Invoke-RestMethod -Uri "$api/$Path" -Method Post -Headers $headers -MaximumRedirection 0 -ContentType 'application/json; charset=utf-8' -Body ($Body | ConvertTo-Json)
}
$project = ([xml](Get-Content "$PSScriptRoot/../src/BuildFinch/BuildFinch.csproj" -Raw)).Project.PropertyGroup
$version = $project.Version
$previous = $project.PreviousRelease
$sha = git rev-parse HEAD
if ((git status --porcelain) -or $sha -cne (Read-GitHub 'branches/main').commit.sha) { throw 'Expected a clean checkout at public main.' }
if ((Read-GitHub 'releases/latest').tag_name -cne $previous -or [version]$version -le [version]$previous) { throw 'Stale release or wrong upgrade source.' }
$runs = (Read-GitHub "actions/workflows/secret-scan.yml/runs?head_sha=$sha&branch=main&event=push").workflow_runs
if (!$runs -or $runs[0].conclusion -ne 'success') { throw 'Wait for the main Secret scan to pass before drafting.' }
Assert-ReleaseFiles $Directory $version (Get-ReleasePublicKey $version) @{}
$existing = @((Read-GitHub 'releases?per_page=100') | Where-Object tag_name -CEQ $version)
if ($existing.Count -gt 1 -or ($existing.Count -eq 1 -and (!$existing[0].draft -or $existing[0].prerelease))) {
    throw 'Will not replace an existing release.'
}
$tag = (Read-GitHub "git/matching-refs/tags/$version") | Where-Object ref -CEQ "refs/tags/$version"
if ($tag) {
    if ($tag.object.type -ne 'tag' -or (Read-GitHub "git/tags/$($tag.object.sha)").object.sha -cne $sha) {
        throw 'The existing tag does not match the build.'
    }
} else {
    $object = Add-GitHub 'git/tags' @{tag=$version;message="BuildFinch $version";type='commit';object=$sha}
    $null = Add-GitHub 'git/refs' @{ref="refs/tags/$version";sha=$object.sha}
}
if ($existing.Count) { $draft = $existing[0] }
else {
    $notes = (Add-GitHub 'releases/generate-notes' @{tag_name=$version;previous_tag_name=$previous;target_commitish=$sha}).body
    $body = @"
$notes

## Installation

Standalone installations from 3.10.2 onward can update in the app. Earlier installations require a fresh install and a new profile.

Use the MSI on Windows x64, the matching arm64 or x64 PKG on macOS 15 or later, or extract the Linux x64 archive and run ./BuildFinch/BuildFinch.

The update manifest is signed. The Windows MSI and macOS PKGs lack OS publisher signatures. The Mac apps are ad hoc signed and the installers are unnotarized. Strict publisher mode blocks these installers.
"@
    $draft = Add-GitHub 'releases' @{tag_name=$version;target_commitish=$sha;name="BuildFinch $version";body=$body;draft=$true;prerelease=$false}
}
if (!$draft.draft -or $draft.tag_name -cne $version -or $draft.prerelease) { throw 'Unexpected release state.' }
$id = [long]$draft.id
$upload = "https://uploads.github.com/repos/michealmueller/BuildFinch/releases/$id/assets"
foreach ($file in Get-ChildItem -LiteralPath $Directory -File) {
    $asset = $draft.assets | Where-Object name -CEQ $file.Name
    if (!$asset) {
        $uri = $upload + '?name=' + [uri]::EscapeDataString($file.Name)
        $asset = Invoke-RestMethod -Uri $uri -Headers $headers -Method Post -InFile $file.FullName -ContentType 'application/octet-stream' -MaximumRedirection 0
    }
    if ($asset.digest -ne "sha256:$((Get-FileHash -LiteralPath $file.FullName).Hash)") { throw "Draft mismatch for $($file.Name)." }
}
Assert-ReleaseDraft (Read-GitHub "releases/$id") $version $Directory
Write-Output "Verified seven files for draft $version. Review and publish at https://github.com/michealmueller/BuildFinch/releases"
