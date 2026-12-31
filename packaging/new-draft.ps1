# Creates or resumes a draft for this exact commit. There is no publish operation here.
param([Parameter(Mandatory)][string]$Directory,
      [Parameter(Mandatory)][long]$StoreArtifactId,
      [Parameter(Mandatory)][string]$StoreSha256,
      [switch]$Recover31012)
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
if ($Recover31012) {
    # Only the reviewed 3.10.12 build may be recovered, never an operator-supplied ref.
    $release = '887c0970a92f47f37a5e6a957c641cf1118558e7'
    if ($version -cne '3.10.12' -or $previous -cne '3.10.11' -or
        $StoreArtifactId -ne 18295649487 -or
        $StoreSha256 -ne 'FFC9AC2B84B4D2364541E496154970B6FEDD20FB2DA468C4A8CE0F5DB0E782E8') {
        throw 'Unexpected recovery version or Store package.'
    }
    git merge-base --is-ancestor $release HEAD
    if ($LASTEXITCODE) { throw 'Release is not an ancestor of main.' }
    $allowed = @('tests/BuildFinch.Tests/UpdateWindowTests.cs', 'packaging/new-draft.ps1',
        'packaging/test-artifact.ps1', '.github/workflows/recover-3.10.12.yml')
    $changes = git diff --no-renames --name-only $release HEAD --
    if ($LASTEXITCODE -or ($changes | Where-Object { $_ -cnotlike 'wiki/*' -and $_ -cnotin $allowed })) {
        throw 'Unexpected changes since the signed release.'
    }
    foreach ($id in 18297762206, $StoreArtifactId) {
        $artifact = Read-GitHub "actions/artifacts/$id"
        if ($id -eq 18297762206 -and $artifact.digest -ne 'sha256:1008b5da9aea01c996174823a7c6dcf6e2f008e6d14410b48881a9423a1f1674') {
            throw 'Unexpected signed archive digest.'
        }
        if ($artifact.expired -or $artifact.workflow_run.id -ne 52885241560 -or
            $artifact.workflow_run.head_sha -cne $release -or $artifact.workflow_run.head_branch -cne 'main') {
            throw 'Unexpected or expired recovery artifact.'
        }
    }
    $sha = $release
}
if ((Read-GitHub 'releases/latest').tag_name -cne $previous -or [version]$version -le [version]$previous) { throw 'Stale release or wrong upgrade source.' }
$runs = (Read-GitHub "actions/workflows/secret-scan.yml/runs?head_sha=$sha&branch=main&event=push").workflow_runs
if (!$runs -or $runs[0].conclusion -ne 'success') { throw 'Wait for the main Secret scan to pass before drafting.' }
Assert-ReleaseFiles $Directory $version (Get-ReleasePublicKey $version) @{}
$existing = @((Read-GitHub 'releases?per_page=100') | Where-Object tag_name -CEQ $version)
if ($existing.Count -gt 1 -or ($existing.Count -eq 1 -and (!$existing[0].draft -or $existing[0].prerelease))) {
    throw 'Will not replace an existing release.'
}
# The Store job uploads raw bytes (archive: false). Even on reruns, publish one stable filename.
if ($StoreArtifactId -le 0 -or $StoreSha256 -notmatch '^[0-9a-f]{64}$') { throw 'Missing Store artifact ID or digest.' }
$storeDir = Join-Path (Get-Item -LiteralPath $Directory).Parent.FullName "store-$StoreArtifactId"
$null = New-Item -ItemType Directory -Path $storeDir -Force
$storePath = Join-Path $storeDir "$(Get-PackageStem $version)-win-x64.msix"
Invoke-WebRequest -Uri "$api/actions/artifacts/$StoreArtifactId/zip" -Headers $headers -OutFile $storePath -TimeoutSec 150
$store = Get-VerifiedStorePackage $storePath $version $StoreSha256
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

MSI, PKG and tar.gz installations from 3.10.2 onward can update in the app. Earlier installations require a fresh install and a new profile.

Use the MSI on Windows x64, the matching arm64 or x64 PKG on macOS 15 or later, or extract the Linux x64 archive and run ./BuildFinch/BuildFinch.

On Linux x64 you can also mark the AppImage executable and launch it, or install the Flatpak bundle. Download the latest version manually if you use the 3.10.11 AppImage. Starting with 3.10.12, AppImageUpdate can discover future releases using the matching .zsync file. Install new Flatpak bundles manually. The CycloneDX JSON file lists detected software dependencies across all four desktop targets.

The unsigned MSIX is for Microsoft Store submission through Partner Center only. Store installations receive updates through Microsoft Store.

The signed SHA256SUMS.txt covers all six desktop packages, the AppImage .zsync file and the SBOM. The signed update manifest covers the MSI, both PKGs and the tar.gz archive. See the [manual verification guide](https://michealmueller.github.io/BuildFinch/signing/) before installing. The Windows MSI and macOS PKGs lack OS publisher signatures. The Mac apps are ad hoc signed and the installers are unnotarized. Strict publisher mode blocks these installers.
"@
    $draft = Add-GitHub 'releases' @{tag_name=$version;target_commitish=$sha;name="BuildFinch $version";body=$body;draft=$true;prerelease=$false}
}
if (!$draft.draft -or $draft.tag_name -cne $version -or $draft.prerelease) { throw 'Unexpected release state.' }
$id = [long]$draft.id
$upload = "https://uploads.github.com/repos/michealmueller/BuildFinch/releases/$id/assets"
foreach ($file in (@(Get-ChildItem -LiteralPath $Directory -File) + $store)) {
    $asset = $draft.assets | Where-Object name -CEQ $file.Name
    if (!$asset) {
        $uri = $upload + '?name=' + [uri]::EscapeDataString($file.Name)
        if ($file.Name -ceq $store.Name) {
            $uri += '&label=' + [uri]::EscapeDataString("$($file.Name) (unsigned, Partner Center only)")
        }
        $asset = Invoke-RestMethod -Uri $uri -Headers $headers -Method Post -InFile $file.FullName -ContentType 'application/octet-stream' -MaximumRedirection 0
    }
    if ($asset.digest -ne "sha256:$((Get-FileHash -LiteralPath $file.FullName).Hash)") { throw "Draft mismatch for $($file.Name)." }
}
Assert-ReleaseDraft (Read-GitHub "releases/$id") $version $Directory $store.FullName $StoreSha256
Write-Output "Verified thirteen files for draft $version. Review and publish at https://github.com/michealmueller/BuildFinch/releases"
