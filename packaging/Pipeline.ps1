# Shared by GitHub Actions and the one-time local transition.
. "$PSScriptRoot/ReleaseChecks.ps1"

function Get-PackageTargets {
    return [ordered]@{'win-x64'='msi'; 'osx-arm64'='pkg'; 'osx-x64'='pkg'; 'linux-x64'='tar.gz'}
}

function Get-PackageNames([string]$Version) {
    $stem = Get-PackageStem $Version
    foreach ($target in (Get-PackageTargets).GetEnumerator()) {
        "$stem-$($target.Key).$($target.Value)"
    }
}

function Invoke-ParallelPackageBuild([Parameter(Mandatory)][string]$OutputDirectory) {
    $ErrorActionPreference = 'Stop'
    # Each process runs build.ps1 once with its own staging area and macOS resources.
    # Only the distinct final package names share a directory.
    $jobs = @()
    try {
        foreach ($rid in (Get-PackageTargets).Keys) {
            $jobs += Start-Job -Name $rid -ArgumentList "$PSScriptRoot/build.ps1",$rid,$OutputDirectory -ScriptBlock {
                param($build, $target, $out)
                $ErrorActionPreference = 'Stop'
                # Mac tools write progress to stderr. build.ps1 makes nonzero exits terminating.
                & $build -Targets $target -OutputDirectory $out 2>&1
            }
        }
        $pending = $jobs
        while ($pending.Count) {
            $job = Wait-Job -Job $pending -Any
            try {
                Receive-Job -Job $job
                if ($job.State -ne 'Completed') { throw "Job ended in state $($job.State)." }
            } catch {
                throw "Package build failed for $($job.Name). $($_.Exception.Message)"
            }
            $seconds = ($job.PSEndTime - $job.PSBeginTime).TotalSeconds
            Write-Host ('{0} finished in {1:N1}s.' -f $job.Name, $seconds)
            $pending = @($pending | Where-Object Id -NE $job.Id)
        }
    } finally {
        $jobs | Remove-Job -Force
    }
}

# Both packaging jobs compare the same commit to its first parent. Check out depth 2.
function Get-FirstParentVersion {
    $parent = git -C "$PSScriptRoot/.." show 'HEAD^:src/BuildFinch/BuildFinch.csproj'
    if ($LASTEXITCODE -ne 0 -or !$parent) { throw 'Cannot read the first parent desktop project.' }
    $version = ([xml]($parent -join "`n")).Project.PropertyGroup.Version
    if (!$version) { throw 'Missing first parent desktop version.' }
    return $version
}

function Get-ReleaseMode([string]$Version, [string]$Before, [string]$Previous) {
    foreach ($v in $Version,$Before,$Previous) { Get-PackageNames $v | Out-Null }
    if ([version]$Version -lt [version]$Before -or [version]$Version -le [version]$Previous) {
        throw 'Version regression or invalid rollback target.'
    }
    if ($Version -eq $Before) { return 'build' }
    if ($Version -eq '3.5.1') { return 'transition' }
    if ([version]$Previous -lt [version]'3.5.1') { throw 'Publish the transition before switching signers.' }
    return 'draft'
}

function Get-PreviousPackages([string]$Directory, [string]$Previous) {
    $names = Get-PackageNames $Previous
    $latest = Invoke-RestMethod 'https://api.github.com/repos/michealmueller/BuildFinch/releases/latest'
    if ($latest.tag_name -cne $Previous -or $latest.draft -or $latest.prerelease) {
        throw 'PreviousRelease must match the latest stable release.'
    }
    foreach ($name in $names) {
        $asset = @($latest.assets | Where-Object name -CEQ $name)
        if ($asset.Count -ne 1 -or $asset[0].state -ne 'uploaded') { throw "Missing prior package $name." }
        $path = Join-Path $Directory $name
        Invoke-WebRequest "https://github.com/michealmueller/BuildFinch/releases/download/$Previous/$name" -OutFile $path
        if ($asset[0].digest -ne "sha256:$((Get-FileHash -LiteralPath $path).Hash)") { throw "Previous package mismatch for $name." }
    }
}

function Assert-BuildArtifact([string]$Directory, [string]$Version, [switch]$ForSigning, [string]$PortableHashes) {
    $names = Get-PackageNames $Version
    $files = @(Get-ChildItem -Force -LiteralPath $Directory)
    $expected = $names + @('SHA256SUMS.txt','updates.json')
    if ($ForSigning) { $expected += Get-PortableNames $Version }
    if ($files.Count -ne $expected.Count -or ($files | Where-Object { $_.PSIsContainer -or $_.LinkType -or $_.Name -cnotin $expected })) {
        throw "Expected exactly $($expected.Count) regular build files."
    }
    # Regenerate both signing inputs from the four downloaded packages.
    . "$PSScriptRoot/UpdateManifest.ps1"
    $expectedBytes = New-ManifestBytes -Directory $Directory -Version $Version
    $checks = New-ChecksumBytes $expectedBytes
    if (![Linq.Enumerable]::SequenceEqual($checks, [IO.File]::ReadAllBytes("$Directory/SHA256SUMS.txt"))) {
        throw 'Build checksum mismatch.'
    }
    $actual = [IO.File]::ReadAllBytes((Join-Path $Directory 'updates.json'))
    if (![Linq.Enumerable]::SequenceEqual([byte[]]$expectedBytes, $actual)) { throw 'Build manifest mismatch.' }
    if (!$ForSigning) { return }

    # Validate the Linux job's outputs without executing them. Only sign filenames derived from the version.
    if ($PortableHashes -cnotmatch '\A[0-9a-f]{64}(,[0-9a-f]{64}){2}\z') { throw 'Missing portable SHA-256 values.' }
    $hashes = $PortableHashes.Split(',')
    $i = 0
    $extra = foreach ($name in Get-PortableNames $Version) {
        $file = Get-Item -LiteralPath (Join-Path $Directory $name)
        if ($file.Length -le 0 -or $file.Length -gt 512MB) { throw "Invalid size for $name." }
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        if ($hash -ne $hashes[$i++]) { throw "Portable checksum mismatch for $name." }
        "$hash  $name"
    }
    $additional = [Text.Encoding]::ASCII.GetBytes(($extra -join "`n") + "`n")
    return @{ Manifest = $expectedBytes; Checksums = [byte[]]($checks + $additional) }
}

function New-PipelineSignature([byte[]]$Bytes, [string]$PublicKey, [string]$Secret,
    [Security.Cryptography.DSASignatureFormat]$Format = 'IeeeP1363FixedFieldConcatenation') {
    $key = [Security.Cryptography.ECDsa]::Create()
    try {
        $private = [Convert]::FromBase64String($Secret)
        try {
            $consumed = 0
            $key.ImportPkcs8PrivateKey($private, [ref]$consumed)
            if ($consumed -ne $private.Length -or $key.KeySize -ne 256 -or
                [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo()) -cne $PublicKey) {
                throw 'The signing secret does not match the application.'
            }
        } finally { [Security.Cryptography.CryptographicOperations]::ZeroMemory($private) }
        $signature = $key.SignData($Bytes, [Security.Cryptography.HashAlgorithmName]::SHA256, $Format)
        if (!$key.VerifyData($Bytes, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256, $Format)) {
            throw 'Invalid release signature.'
        }
        return ,$signature
    } finally { $key.Dispose() }
}
