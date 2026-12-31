# Offline by default. A draft can be checked independently of the final publish action.
param([Parameter(Mandatory)][string]$Directory, [switch]$AllowUnsignedInstallers,
      [string]$StorePackage, [string]$StoreSha256,
      [long]$DraftId, [switch]$Publish)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/ReleaseChecks.ps1"
$folder = (Resolve-Path -LiteralPath $Directory).Path
$version = ([xml](Get-Content "$PSScriptRoot/../src/BuildFinch/BuildFinch.csproj" -Raw)).Project.PropertyGroup.Version
$publicKey = Get-ReleasePublicKey $version
$publishers = Get-ReleasePublishers $folder $version -AllowUnsignedInstallers:$AllowUnsignedInstallers
Assert-ReleaseFiles $folder $version $publicKey $publishers
Write-Output "Verified the eleven release files outside the Store package for $version."
if ($StorePackage -or $StoreSha256 -or $DraftId -gt 0) {
    $null = Get-VerifiedStorePackage $StorePackage $version $StoreSha256
    Write-Output "Verified the Store MSIX for $version."
}
if ($Publish -and $DraftId -le 0) { throw 'Supply a positive GitHub draft ID for publishing.' }
if ($DraftId -le 0) { return }
$repo = 'https://github.com/michealmueller/BuildFinch.git'
$api = 'https://api.github.com/repos/michealmueller/BuildFinch'
$commit = git -C "$PSScriptRoot/.." rev-parse HEAD
if ((git -C "$PSScriptRoot/.." status --porcelain) -or
    !(git ls-remote $repo "refs/tags/$version^{}" | Where-Object { $_.StartsWith($commit) }) -or
    !(git ls-remote $repo refs/heads/main | Where-Object { $_.StartsWith($commit) })) {
    throw 'Expected a clean checkout matching both public main and the annotated release tag.'
}
$auth = "protocol=https`nhost=github.com`n`n" | git credential fill
$token = ($auth | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
if (!$token) { throw 'GitHub credentials unavailable.' }
$headers = @{ Authorization="Bearer $token"; 'User-Agent'='BuildFinch-Release' }
$endpoint = "$api/releases/$DraftId"
$draft = Invoke-RestMethod -Uri $endpoint -Headers $headers -MaximumRedirection 0
Assert-ReleaseDraft $draft $version $folder $StorePackage $StoreSha256
Write-Output "Verified the GitHub draft for $version."
if ($Publish) {
    $published = Invoke-RestMethod -Method Patch -Uri $endpoint -Headers $headers -MaximumRedirection 0 -ContentType 'application/json' -Body '{"draft":false,"make_latest":"true"}'
    if ($published.draft -or $published.tag_name -cne $version) { throw 'Publication could not be confirmed.' }
    Write-Output $published.html_url
}
