$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/PackageNames.ps1"
. "$PSScriptRoot/StorePackage.ps1"

function Get-SubmissionNotes([string[]]$Lines, [version]$Base, [version]$Current) {
    if ($Base -and $Base -ge $Current) { throw 'Choose an earlier Store version.' }
    $include = $false
    $seen = @()
    $notes = foreach ($line in $Lines) {
        if ($line -match '^## (\d+\.\d+\.\d+)\b') {
            $number = [version]$Matches[1]
            $seen += $number
            $include = if ($Base) { $number -gt $Base -and $number -le $Current } else { $number -eq $Current }
        } elseif ($line -match '^## ') { $include = $false }
        elseif ($include -and $line.StartsWith('- ')) { $line }
    }
    if ($Current -notin $seen -or ($Base -and $Base -notin $seen) -or !$notes) { throw 'Missing release notes or baseline.' }
    return ($notes -join [Environment]::NewLine)
}
if ($MyInvocation.InvocationName -eq '.') { return }

$api = "https://api.github.com/repos/$env:GITHUB_REPOSITORY"
function Read-Repository([string]$Resource) {
    Invoke-RestMethod "$api/$Resource" -Headers @{Authorization="Bearer $env:GH_TOKEN"} -MaximumRedirection 0
}
$id = if ($env:RELEASE_ID) { $env:RELEASE_ID } else { 'latest' }
$release = Read-Repository "releases/$id"
$v = $release.tag_name
if ($release.draft -or $release.prerelease -or $v -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected stable release' }
$commit = (Read-Repository "commits/$v").sha
$runs = (Read-Repository "actions/workflows/installers.yml/runs?branch=main&event=push&status=success&head_sha=$commit").workflow_runs
$name = "$(Get-PackageStem $v)-win-x64.msix"
$artifact = foreach ($run in $runs) {
    if ($run.head_sha -ceq $commit) {
        (Read-Repository "actions/runs/$($run.id)/artifacts").artifacts | Where-Object name -CEQ $name
    }
}
$asset = @($release.assets | Where-Object name -CEQ $name)
if (@($artifact).Count -ne 1 -or $asset.Count -ne 1 -or $artifact.digest -notmatch '^sha256:[a-f0-9]{64}$' -or
    $artifact.digest -ne $asset[0].digest) { throw 'Store job and release disagree.' }
$url = "https://github.com/$env:GITHUB_REPOSITORY/releases/download/$v/$name"
if ($asset[0].browser_download_url -cne $url) { throw 'Unexpected release URL.' }
$path = Join-Path $env:RUNNER_TEMP $name
Invoke-WebRequest $url -OutFile $path
$hash = (Get-FileHash $path -Algorithm SHA256).Hash
if ("sha256:$hash" -ne $artifact.digest) { throw 'MSIX digest mismatch.' }
$layout = Join-Path $env:RUNNER_TEMP "store-$v"
[IO.Compression.ZipFile]::ExtractToDirectory($path,$layout)
Assert-StoreLayout $layout $v $env:STORE_NAME $env:STORE_PUBLISHER $env:STORE_DISPLAY
$baseline = if ($env:BASELINE) { $env:BASELINE }
if ($baseline -and $baseline -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid baseline.' }
$notes = Get-SubmissionNotes (Get-Content CHANGELOG.md) $baseline $v
$partner = 'https://partner.microsoft.com/dashboard/apps-and-games/overview'
if ($env:PRODUCT -cmatch '^[A-Z0-9]{12}$') { $partner = "https://partner.microsoft.com/dashboard/products/$env:PRODUCT/overview" }
@(
    "## BuildFinch $v for Microsoft Store"
    "[Download verified MSIX]($url) · [Partner Center]($partner)"
    "SHA-256 $hash"
    ''
    if ($baseline) { "### What's new since $baseline" }
    else { "### What's new in $v"; 'Current release only. Set LAST_STORE_VERSION to include earlier changes.' }
    '~~~text'
    $notes
    '~~~'
    '- [ ] Confirm the existing product identity and reserve the BuildFinch display name in Partner Center before submitting the renamed app.'
    '- [ ] Upload the verified MSIX and paste the reviewed notes.'
    '- [ ] Review and submit for certification. Update LAST_STORE_VERSION after submission.'
) >> $env:GITHUB_STEP_SUMMARY
