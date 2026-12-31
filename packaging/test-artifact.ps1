# Isolated pipeline rehearsal. No real API calls, Git writes or production keys.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Pipeline.ps1"
. "$PSScriptRoot/UpdateManifest.ps1"
function Confirm-Artifact([bool]$Result, [string]$Name) {
    if (!$Result) { throw "Failed $Name" }
    Write-Output "Passed $Name"
}
function Expect-Rejection([scriptblock]$Action, [string]$Message) {
    try { & $Action } catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        Write-Output "Rejected $Message"
        return
    }
    throw "Expected $Message"
}
Confirm-Artifact (!(Test-CompatibleRelease '3.10.0')) 'incompatible installation identity'
Confirm-Artifact (Test-CompatibleRelease '3.10.2') 'first compatible installation identity'
Confirm-Artifact ((Get-PackageNames "3.10.2")[0] -ceq "BuildFinch-3.10.2-win-x64.msi") 'BuildFinch package name'
& {
    $LASTEXITCODE = 0
    function git {
        if ($args[-2] -cne 'show' -or $args[-1] -cne 'HEAD^:src/BuildFinch/BuildFinch.csproj') {
            throw 'Unexpected parent lookup'
        }
        return $parentProject
    }
    $parentProject = '<Project><PropertyGroup><Version>4.0.1</Version><PreviousRelease>4.0.0</PreviousRelease></PropertyGroup></Project>'
    Confirm-Artifact ((Get-ReleaseMode '4.0.1' (Get-FirstParentVersion) '4.0.0') -eq 'build') 'unchanged version is validation only'
    Confirm-Artifact ((Get-ReleaseMode '4.0.2' (Get-FirstParentVersion) '4.0.1') -eq 'draft') 'version bump uses the first parent'
    $parentProject = '<Project />'
    Expect-Rejection { Get-FirstParentVersion } 'Missing first parent desktop version'
    $parentProject = $null
    Expect-Rejection { Get-FirstParentVersion } 'Cannot read the first parent'
}
Confirm-Artifact ((Get-ReleaseMode '3.5.1' '3.5.1' '3.5.0') -eq 'build') 'ordinary merge'
Confirm-Artifact ((Get-ReleaseMode '3.5.1' '3.5.0' '3.5.0') -eq 'transition') 'signer transition'
Confirm-Artifact ((Get-ReleaseMode '3.6.0' '3.5.1' '3.5.1') -eq 'draft') 'version bump'
Expect-Rejection { Get-ReleaseMode '3.6.0' '3.5.1' '3.5.0' } 'Publish the transition'
Expect-Rejection { Get-ReleaseMode '3.5.1' '3.6.0' '3.5.0' } 'Version regression'
Expect-Rejection { Get-ReleaseMode '3.6.0-beta' '3.5.1' '3.5.1' } 'stable three-part'
Confirm-Artifact ((Get-ReleasePublicKey '3.5.1') -cne (Get-ReleasePublicKey '3.5.2')) 'distinct production pins'
$testKey = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$work = [IO.Directory]::CreateTempSubdirectory()
$savedToken = $env:GH_TOKEN
$savedSigner = $env:BUILDFINCH_UPDATE_SIGNING_KEY
try {
    $root = $work.FullName
    $tools = $work.CreateSubdirectory('packaging').FullName
    $src = $work.CreateSubdirectory('src/BuildFinch/Updates').FullName
    $dir = $work.CreateSubdirectory('artifact').FullName
    foreach ($script in 'build-artifact','sign-artifact','Pipeline','PackageNames','UpdateManifest','ReleaseChecks','new-draft') {
        Copy-Item -LiteralPath "$PSScriptRoot/$script.ps1" -Destination $tools
    }
    # No worker can finish until all four have started. Use a real native exit
    # code to distinguish macOS progress on stderr from a failed packaging tool.
    Set-Content "$tools/build.ps1" @'
param([string[]]$Targets, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ($Targets.Count -ne 1) { throw 'Expected one target per process.' }
New-Item -ItemType File -Path "$OutputDirectory/$Targets.ready" | Out-Null
$timer = [Diagnostics.Stopwatch]::StartNew()
while (@(Get-ChildItem -LiteralPath $OutputDirectory -Filter '*.ready').Count -lt 4) {
    if ($timer.Elapsed.TotalSeconds -gt 15) { throw 'Package builds did not overlap.' }
    Start-Sleep -Milliseconds 50
}
if ($Targets[0] -eq 'osx-x64') {
    $code = if (Test-Path "$PSScriptRoot/fail") { 7 } else { 0 }
    pwsh -NoProfile -NonInteractive -Command "[Console]::Error.WriteLine('packaging progress'); exit $code"
}
'@
    & {
        . "$tools/Pipeline.ps1"
        $parallel = $work.CreateSubdirectory('parallel').FullName
        Invoke-ParallelPackageBuild $parallel | Out-Null
        $started = (Get-ChildItem -LiteralPath $parallel -File).BaseName | Sort-Object
        Confirm-Artifact (($started -join ',') -ceq 'linux-x64,osx-arm64,osx-x64,win-x64') 'four concurrent standalone targets'
    }
    Push-Location $root
    try {
        Set-Content "$tools/fail" 'simulate a failed package'
        Set-Content "$src/../BuildFinch.csproj" '<Project><PropertyGroup><Version>4.0.1</Version><PreviousRelease>4.0.0</PreviousRelease></PropertyGroup></Project>'
        Expect-Rejection { & "$tools/build-artifact.ps1" -Before '4.0.1' } 'Package build failed for osx-x64'
        Confirm-Artifact (!(Get-ChildItem -LiteralPath 'dist/artifact')) 'failed package blocks artifact assembly'
    } finally { Pop-Location }
    $pin = [Convert]::ToBase64String($testKey.ExportSubjectPublicKeyInfo())
    $secret = [Convert]::ToBase64String($testKey.ExportPkcs8PrivateKey())
    Set-Content "$src/actions-public-key.txt" $pin
    function New-Fixture([string]$Number) {
        Set-Content "$src/../BuildFinch.csproj" "<Project><PropertyGroup><Version>$Number</Version><PreviousRelease>3.5.1</PreviousRelease></PropertyGroup></Project>"
        foreach ($name in Get-PackageNames $Number) {
            [IO.File]::WriteAllText("$dir/$name", $name)
        }
        Write-UpdateManifest $dir $Number
    }
    New-Fixture '3.5.1'
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    & "$tools/sign-artifact.ps1" $dir
    Confirm-Artifact (!(Test-Path "$dir/updates.json.sig") -and !(Test-Path "$dir/SHA256SUMS.txt.sig")) 'transition never gets hosted signature'
    $dir = $work.CreateSubdirectory('future').FullName
    New-Fixture '3.10.2'
    Expect-Rejection { & "$tools/sign-artifact.ps1" $dir } 'secret is unavailable'
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    Expect-Rejection { & "$tools/sign-artifact.ps1" $dir } '10 regular build files'
    $names = Get-PortableNames '3.10.2'
    Confirm-Artifact ($names[0] -ceq 'BuildFinch-3.10.2-x86_64.AppImage' -and
        $names[1] -ceq "$($names[0]).zsync") 'AppImage and matching update filename'
    $hashes = foreach ($name in Get-PortableNames '3.10.2') {
        [IO.File]::WriteAllText("$dir/$name", $name)
        (Get-FileHash "$dir/$name").Hash.ToLowerInvariant()
    }
    $portableHashes = $hashes -join ','
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    Expect-Rejection { & "$tools/sign-artifact.ps1" $dir } 'Missing portable SHA-256'
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    Expect-Rejection { & "$tools/sign-artifact.ps1" $dir -PortableHashes (($hashes[2],$hashes[1],$hashes[0],$hashes[3]) -join ',') } 'Portable checksum mismatch'
    Expect-Rejection { New-PipelineSignature ([byte[]]@(1)) 'another-key' $secret } 'does not match'
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    [IO.File]::AppendAllText("$dir/SHA256SUMS.txt", "`n")
    Expect-Rejection { & "$tools/sign-artifact.ps1" $dir } 'checksum mismatch'
    Confirm-Artifact (!(Test-Path "$dir/*.sig")) 'altered checksums block both signatures'
    New-Fixture '3.10.2'
    Add-Content "$dir/updates.json" ' '
    Expect-Rejection { Assert-BuildArtifact $dir '3.10.2' -ForSigning } 'manifest mismatch'
    New-Fixture '3.10.2'
    Add-Content "$dir/BuildFinch-3.10.2-win-x64.msi" 'changed'
    Expect-Rejection { Assert-BuildArtifact $dir '3.10.2' -ForSigning } 'checksum mismatch'
    New-Fixture '3.10.2'
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    & "$tools/sign-artifact.ps1" $dir -PortableHashes $portableHashes
    $checks = @(Get-Content "$dir/SHA256SUMS.txt")
    $manifest = Get-Content "$dir/updates.json" -Raw | ConvertFrom-Json
    Confirm-Artifact ($checks.Count -eq 8 -and $manifest.files.Count -eq 4 -and
        $manifest.targets.Count -eq 4 -and !($manifest.files.name -match 'AppImage|flatpak|cdx')) 'eight signed downloads and four update targets'
    foreach ($name in Get-PortableNames '3.10.2') {
        $file = "$dir/$name"
        [IO.File]::AppendAllText($file, 'tampered')
        Expect-Rejection { Assert-ReleaseFiles $dir '3.10.2' $pin @{} } 'Invalid signed download'
        [IO.File]::WriteAllText($file, $name)
    }
    Assert-ReleaseFiles $dir '3.10.2' $pin @{}
    Expect-Rejection { Assert-BuildArtifact $dir '3.10.2' } '6 regular build files'

    if (Get-Command openssl -ErrorAction SilentlyContinue) {
        [IO.File]::WriteAllText("$root/public.pem", $testKey.ExportSubjectPublicKeyInfoPem())
        & openssl dgst -sha256 -verify "$root/public.pem" -signature "$dir/SHA256SUMS.txt.sig" "$dir/SHA256SUMS.txt"
        Confirm-Artifact ($LASTEXITCODE -eq 0) 'OpenSSL verifies the checksum signature'
    }

    $env:GH_TOKEN = 'test'
    $mock = @{sha=('a' * 40); scan='success'; uploads=0; tag=$null; release=$null}
    $storeName = 'BuildFinch-3.10.2-win-x64.msix'
    $mock.bytes = [byte[]](80,75,3,4,1,2,3)
    $storeHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($mock.bytes))
    $inputs = @{Directory=$dir; StoreArtifactId=12345678901; StoreSha256=$storeHash}
    function Invoke-WebRequest($Uri,$Headers,$OutFile,$TimeoutSec) {
        if ($Uri -cne 'https://api.github.com/repos/michealmueller/BuildFinch/actions/artifacts/12345678901/zip' -or
            $Headers.Authorization -cne 'Bearer test' -or (Split-Path $OutFile -Leaf) -cne $storeName) {
            throw 'Unexpected Store download'
        }
        [IO.File]::WriteAllBytes($OutFile,$mock.bytes)
    }
    function git {
        switch ($args[0]) {
            'rev-parse' { return $mock.sha }
            'status' { return }
            'merge-base' { $global:LASTEXITCODE = 0 }
            'diff' { return $mock.changes }
            default { throw 'Unexpected git operation' }
        }
    }
    function Invoke-RestMethod($Uri,$Headers,$Method,$Body,$MaximumRedirection,$ContentType,$InFile) {
        if ($Method -and $Method -ne 'Post') { throw 'Unexpected HTTP method' }
        switch -Wildcard ($Uri) {
            '*/branches/main' { return @{commit=@{sha=$mock.sha}} }
            '*/releases/latest' { return @{tag_name=$mock.latest} }
            '*/actions/artifacts/*' { return $mock.artifact }
            '*/actions/workflows/*' { $mock.scanUri=$Uri; return @{workflow_runs=@(@{conclusion=$mock.scan})} }
            '*/releases?per_page=*' { return $mock.release }
            '*/git/matching-refs/*' { return $mock.tag }
            '*/git/tags' { return @{sha='tag-sha'} }
            '*/git/tags/tag-sha' { return @{object=@{sha=$mock.sha}} }
            '*/git/refs' { $mock.tag=@{ref='refs/tags/3.10.2';object=@{type='tag';sha='tag-sha'}}; return }
            '*/releases/generate-notes' { return @{body='Changes'} }
            '*/releases' {
                $mock.release = $Body | ConvertFrom-Json -AsHashtable
                if (!$mock.release.draft) { throw 'Publishing is forbidden' }
                $mock.release.assets = @()
                $mock.release.id = 10
                return $mock.release
            }
            '*/releases/10/assets*' {
                $file = Get-Item -LiteralPath $InFile
                if ($file.Name -ceq $storeName -and [uri]::UnescapeDataString($Uri) -notlike '*&label=*unsigned, Partner Center only*') {
                    throw 'Missing Store submission label'
                }
                $uploaded = @{name=$file.Name;state='uploaded';size=$file.Length;digest="sha256:$((Get-FileHash $file.FullName).Hash)"}
                $mock.release.assets += $uploaded
                $mock.uploads++
                return $uploaded
            }
            '*/releases/10' { return $mock.release }
            default { throw 'Unexpected request' }
        }
    }
    $mock.scan='failure'
    $mock.latest='3.10.11'
    $fixture = Get-Content "$src/../BuildFinch.csproj" -Raw
    Set-Content "$src/../BuildFinch.csproj" '<Project><PropertyGroup><Version>3.10.12</Version><PreviousRelease>3.10.11</PreviousRelease></PropertyGroup></Project>'
    $recovery = @{Directory=$dir; Recover31012=$true; StoreArtifactId=18295649487
        StoreSha256='FFC9AC2B84B4D2364541E496154970B6FEDD20FB2DA468C4A8CE0F5DB0E782E8'}
    $mock.changes='src/BuildFinch/Program.cs'
    Expect-Rejection { & "$tools/new-draft.ps1" @recovery } 'Unexpected changes'
    $mock.changes='wiki/Home.md','packaging/new-draft.ps1'
    $original='887c0970a92f47f37a5e6a957c641cf1118558e7'
    $mock.artifact=@{expired=$false; workflow_run=@{id=1; head_sha=$original; head_branch='main'}
        digest='sha256:1008b5da9aea01c996174823a7c6dcf6e2f008e6d14410b48881a9423a1f1674'}
    Expect-Rejection { & "$tools/new-draft.ps1" @recovery } 'Unexpected or expired'
    $mock.artifact.workflow_run.id=52885241560
    Expect-Rejection { & "$tools/new-draft.ps1" @recovery } 'Secret scan'
    Confirm-Artifact ($mock.scanUri.Contains("head_sha=$original&") -and !$mock.tag -and !$mock.release) 'recovery checks the signed commit before writes'
    Set-Content "$src/../BuildFinch.csproj" $fixture
    $mock.latest='3.5.1'
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'Secret scan'
    $mock.scan='success'
    $checksumPath = "$dir/SHA256SUMS.txt.sig"
    $savedSignature = [IO.File]::ReadAllBytes($checksumPath)
    [IO.File]::Delete($checksumPath)
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'twelve regular release files'
    [IO.File]::WriteAllBytes($checksumPath, $savedSignature)
    $inputs.StoreArtifactId=0
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'Missing Store artifact'
    $inputs.StoreArtifactId=12345678901
    $inputs.StoreSha256='0' * 64
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'Unexpected Store MSIX'
    Confirm-Artifact (!$mock.tag -and !$mock.release) 'fail before creating tag or draft'
    $inputs.StoreSha256=$storeHash
    & "$tools/new-draft.ps1" @inputs
    $msix = @($mock.release.assets | Where-Object name -CEQ $storeName)
    Confirm-Artifact ($msix.Count -eq 1 -and $msix[0].digest -eq "sha256:$storeHash" -and
        $mock.release.body -match 'unsigned MSIX' -and $mock.uploads -eq 13) 'verified MSIX in draft'
    Assert-ReleaseFiles $dir '3.10.2' $pin @{}
    & "$tools/new-draft.ps1" @inputs
    Confirm-Artifact ($mock.uploads -eq 13 -and $mock.release.draft) 'retry without replacing assets or publishing'
    $msix[0].digest='sha256:wrong'
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'Draft mismatch'
    $mock.release.assets=@($mock.release.assets | Where-Object name -CNE $storeName)
    & "$tools/new-draft.ps1" @inputs
    Confirm-Artifact ($mock.uploads -eq 14 -and $mock.release.assets.Count -eq 13) 'resume just the missing MSIX'
    $mock.release.draft=$false
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'existing release'
} finally {
    $env:GH_TOKEN = $savedToken
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $savedSigner
    $testKey.Dispose()
    $work.Delete($true)
}
