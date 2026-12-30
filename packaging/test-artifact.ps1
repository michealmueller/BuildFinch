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
        $incoming = $work.CreateSubdirectory('dist/incoming').FullName
        $hashes = @{}
        foreach ($target in (Get-PackageTargets).GetEnumerator()) {
            $name = "BuildFinch-4.0.1-$($target.Key).$($target.Value)"
            Set-Content -LiteralPath "$incoming/$name" $name
            $hashes[$target.Key] = (Get-FileHash -LiteralPath "$incoming/$name").Hash
        }
        Assert-StandalonePackages $incoming '4.0.1' $hashes
        Confirm-Artifact ($hashes.Count -eq 4) 'four standalone packages match their runner hashes'
        Expect-Rejection { Assert-StandalonePackages $incoming '4.0.2' $hashes } 'Missing regular package'
        $missing = $hashes.Clone()
        $missing.Remove('linux-x64')
        Expect-Rejection { & "$tools/build-artifact.ps1" -Before '4.0.1' -PackageHashes $missing } 'Expected four package files'
        Add-Content "$incoming/BuildFinch-4.0.1-osx-x64.pkg" 'changed in transit'
        Expect-Rejection { & "$tools/build-artifact.ps1" -Before '4.0.1' -PackageHashes $hashes } 'Runner hash mismatch for BuildFinch-4.0.1-osx-x64.pkg'
        Set-Content "$incoming/updates.json" 'unexpected metadata'
        Expect-Rejection { & "$tools/build-artifact.ps1" -Before '4.0.1' -PackageHashes $hashes } 'Expected four package files'
        Confirm-Artifact (!(Get-ChildItem -LiteralPath 'dist/artifact')) 'incomplete runner outputs never trigger local rebuilds'
    } finally { Pop-Location }
    $pin = [Convert]::ToBase64String($testKey.ExportSubjectPublicKeyInfo())
    $secret = [Convert]::ToBase64String($testKey.ExportPkcs8PrivateKey())
    Set-Content "$src/actions-public-key.txt" $pin
    function New-Fixture([string]$Number) {
        Set-Content "$src/../BuildFinch.csproj" "<Project><PropertyGroup><Version>$Number</Version><PreviousRelease>3.5.1</PreviousRelease></PropertyGroup></Project>"
        $lines = foreach ($name in Get-PackageNames $Number) {
            [IO.File]::WriteAllText("$dir/$name", $name)
            "$((Get-FileHash "$dir/$name").Hash)  $name"
        }
        Set-Content "$dir/SHA256SUMS.txt" $lines
        Write-UpdateManifest $dir $Number
    }
    New-Fixture '3.5.1'
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    & "$tools/sign-artifact.ps1" $dir
    Confirm-Artifact (!(Test-Path "$dir/updates.json.sig")) 'transition never gets hosted signature'
    $dir = $work.CreateSubdirectory('future').FullName
    New-Fixture '3.10.2'
    Expect-Rejection { & "$tools/sign-artifact.ps1" $dir } 'secret is unavailable'
    Expect-Rejection { New-PipelineSignature ([byte[]]@(1)) 'another-key' $secret } 'does not match'
    Add-Content "$dir/updates.json" ' '
    Expect-Rejection { Assert-BuildArtifact $dir '3.10.2' } 'manifest mismatch'
    New-Fixture '3.10.2'
    Add-Content "$dir/BuildFinch-3.10.2-win-x64.msi" 'changed'
    Expect-Rejection { Assert-BuildArtifact $dir '3.10.2' } 'checksum mismatch'
    New-Fixture '3.10.2'
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $secret
    & "$tools/sign-artifact.ps1" $dir
    Assert-ReleaseFiles $dir '3.10.2' $pin @{}
    Expect-Rejection { Assert-BuildArtifact $dir '3.10.2' } 'six regular build files'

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
    function git { if ($args[0] -eq 'rev-parse') { return $mock.sha }; if ($args[0] -ne 'status') { throw 'Unexpected git operation' } }
    function Invoke-RestMethod($Uri,$Headers,$Method,$Body,$MaximumRedirection,$ContentType,$InFile) {
        if ($Method -and $Method -ne 'Post') { throw 'Unexpected HTTP method' }
        switch -Wildcard ($Uri) {
            '*/branches/main' { return @{commit=@{sha=$mock.sha}} }
            '*/releases/latest' { return @{tag_name='3.5.1'} }
            '*/actions/workflows/*' { return @{workflow_runs=@(@{conclusion=$mock.scan})} }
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
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'Secret scan'
    $mock.scan='success'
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
        $mock.release.body -match 'unsigned MSIX' -and $mock.uploads -eq 8) 'verified MSIX in draft'
    Assert-ReleaseFiles $dir '3.10.2' $pin @{}
    & "$tools/new-draft.ps1" @inputs
    Confirm-Artifact ($mock.uploads -eq 8 -and $mock.release.draft) 'retry without replacing assets or publishing'
    $msix[0].digest='sha256:wrong'
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'Draft mismatch'
    $mock.release.assets=@($mock.release.assets | Where-Object name -CNE $storeName)
    & "$tools/new-draft.ps1" @inputs
    Confirm-Artifact ($mock.uploads -eq 9 -and $mock.release.assets.Count -eq 8) 'resume just the missing MSIX'
    $mock.release.draft=$false
    Expect-Rejection { & "$tools/new-draft.ps1" @inputs } 'existing release'
} finally {
    $env:GH_TOKEN = $savedToken
    $env:BUILDFINCH_UPDATE_SIGNING_KEY = $savedSigner
    $testKey.Dispose()
    $work.Delete($true)
}
