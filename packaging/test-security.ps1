# Offline tests. Never submit a release, start an MSI or access the production signing key.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ReleaseChecks.ps1"
. "$PSScriptRoot/../src/BuildFinch/Updates/WindowsRollback.ps1"
function Assert-SecurityResult([bool]$Result, [string]$Label) {
    if (!$Result) { throw "Failed $Label" }
    Write-Output "Passed $Label"
}
function Assert-Refused([scriptblock]$Action, [string]$Message) {
    try { & $Action } catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        Write-Output "Rejected $Message"
        return
    }
    throw "Expected rejection of $Message"
}

$work = [IO.Directory]::CreateTempSubdirectory()
$dir = $work.CreateSubdirectory('standalone').FullName
$testSigner = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$testKey = [Convert]::ToBase64String($testSigner.ExportSubjectPublicKeyInfo())
$names = 'BUILDFINCH_CURRENT','BUILDFINCH_OLD','BUILDFINCH_CURRENT_HASH','BUILDFINCH_OLD_HASH','BUILDFINCH_WINDOWS_THUMBPRINT'
$names += 'BUILDFINCH_LOG_REMOVE','BUILDFINCH_LOG_RESTORE','BUILDFINCH_LOG_FALLBACK'
$original = @{}
foreach ($name in $names) { $original[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
    $env:BUILDFINCH_WINDOWS_THUMBPRINT = 'invalid'
    Assert-Refused { & "$PSScriptRoot/check-signing.ps1" -Target Windows | Out-Null } 'Signing prerequisites missing'
    Assert-Refused { & "$PSScriptRoot/check-signing.ps1" -Target Mac | Out-Null } 'Signing prerequisites missing'
    $pins = @{}
    $version = '8.1.0'
    $files = foreach ($rid in 'win-x64','osx-x64','osx-arm64','linux-x64') {
        $extension = if ($rid -like 'osx*') { 'pkg' } elseif ($rid -eq 'win-x64') { 'msi' } else { 'tar.gz' }
        $name = "BuildFinch-$version-$rid.$extension"
        [IO.File]::WriteAllText("$dir/$name",$rid)
        @{ platform=$rid; name=$name; size=$rid.Length; sha256=(Get-FileHash "$dir/$name").Hash }
    }
    $lines = $files | ForEach-Object { "$($_.sha256)  $($_.name)" }
    foreach ($name in Get-PortableNames $version) {
        [IO.File]::WriteAllText("$dir/$name", $name)
        $lines += "$((Get-FileHash "$dir/$name").Hash)  $name"
    }
    $checks = [Text.Encoding]::ASCII.GetBytes(($lines -join "`n") + "`n")
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt",$checks)
    $checksumSignature = $testSigner.SignData($checks, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt.sig",$checksumSignature)
    $listing = @{product='BuildFinch'; version=$version; files=$files; targets=$files.platform} | ConvertTo-Json -Depth 5
    [IO.File]::WriteAllText("$dir/updates.json",$listing)
    $signature = $testSigner.SignData([Text.Encoding]::UTF8.GetBytes($listing),[Security.Cryptography.HashAlgorithmName]::SHA256)
    [IO.File]::WriteAllBytes("$dir/updates.json.sig",$signature)
    function Test-Bundle { Assert-ReleaseFiles $dir $version $testKey $pins }
    Test-Bundle
    $assets = foreach ($file in Get-ChildItem -LiteralPath $dir) {
        @{ name=$file.Name; state='uploaded'; size=$file.Length; digest="sha256:$((Get-FileHash $file.FullName).Hash)" }
    }
    $store = Join-Path $work.FullName "BuildFinch-$version-win-x64.msix"
    [IO.File]::WriteAllText($store,'store')
    $storeHash=(Get-FileHash $store).Hash
    $msix=@{name=(Split-Path $store -Leaf); state='uploaded'; size=5; digest="sha256:$storeHash"}
    $draft = @{ draft=$true; prerelease=$false; tag_name=$version; assets=$assets }
    function Test-Draft { Assert-ReleaseDraft $draft $version $dir $store $storeHash }
    Assert-Refused { Test-Draft } 'thirteen assets'
    $draft.assets=$assets + $msix
    Test-Draft
    Assert-Refused { Get-VerifiedStorePackage $store '8.0.0' $storeHash } 'Unexpected Store MSIX'
    Assert-Refused { Get-VerifiedStorePackage "$store.missing" $version $storeHash } 'Missing Store MSIX'
    $msix.state='starter'
    Assert-Refused { Test-Draft } 'Draft does not match'
    $msix.state='uploaded'
    $draft.assets=$assets + $msix + $msix
    Assert-Refused { Test-Draft } 'thirteen assets'
    $draft.assets=$assets + $msix
    Write-Output 'Passed complete signed release and matching draft'
    $draft.assets[0].digest = 'sha256:wrong'
    Assert-Refused { Test-Draft } 'Draft does not match'
    $draft.Remove('prerelease')
    Assert-Refused { Test-Draft } 'stable draft'
    $draft.prerelease = $true
    Assert-Refused { Test-Draft } 'stable draft'
    $pins['win-x64'] = 'F' * 64
    Assert-Refused { Test-Bundle } 'Invalid release file or publisher'
    $pins.Clear()
    [IO.File]::WriteAllText("$dir/updates.json",$listing + ' ')
    Assert-Refused { Test-Bundle } 'Invalid release manifest signature'
    [IO.File]::WriteAllText("$dir/updates.json",$listing)
    $signature[5] = $signature[5] -bxor 1
    [IO.File]::WriteAllBytes("$dir/updates.json.sig",$signature)
    Assert-Refused { Test-Bundle } 'Invalid release manifest signature'
    $signature[5] = $signature[5] -bxor 1
    [IO.File]::WriteAllBytes("$dir/updates.json.sig",$signature)
    [IO.File]::WriteAllText("$dir/$($files[0].name)",'tamper!')
    Assert-Refused { Test-Bundle } 'Invalid release file'
    [IO.File]::WriteAllText("$dir/$($files[0].name)",$files[0].platform)
    # Even a valid signature cannot authorize checksums that disagree with the packages.
    $wrong = [Text.Encoding]::ASCII.GetBytes([Text.Encoding]::ASCII.GetString($checks).Replace($files[0].sha256, ('0' * 64)))
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt",$wrong)
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt.sig", $testSigner.SignData($wrong,
        [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence))
    Assert-Refused { Test-Bundle } 'Invalid release file'
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt.sig",$checksumSignature)
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt",$checks)
    [IO.File]::AppendAllText("$dir/SHA256SUMS.txt","`n")
    Assert-Refused { Test-Bundle } 'Invalid checksum signature'
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt",$checks)
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt.sig",$signature)
    Assert-Refused { Test-Bundle } 'Invalid checksum signature'
    [IO.File]::Delete("$dir/SHA256SUMS.txt.sig")
    Assert-Refused { Test-Bundle } 'twelve regular release files'
    [IO.File]::WriteAllBytes("$dir/SHA256SUMS.txt.sig",$checksumSignature)
    Test-Bundle
    [IO.File]::Delete("$dir/updates.json.sig")
    Assert-Refused { Test-Bundle } 'twelve regular release files'

    function Get-AuthenticodeSignature { return $fakeSignature }
    $fakeSignature = @{Status='NotSigned'}
    Assert-Refused { Get-WindowsPublisher 'sample.msi' } 'Windows publisher'
    Assert-SecurityResult ($null -eq (Get-WindowsPublisher 'sample.msi' -AllowUnsignedInstallers)) 'explicit unsigned policy'
    $fakeSignature.Status = 'HashMismatch'
    Assert-Refused { Get-WindowsPublisher 'sample.msi' -AllowUnsignedInstallers } 'Windows publisher'
    $fakeSignature = @{Status='Valid';SignerCertificate=@{Thumbprint='other'};TimeStamperCertificate='present'}
    $env:BUILDFINCH_WINDOWS_THUMBPRINT = 'A' * 40
    Assert-Refused { Get-WindowsPublisher 'sample.msi' -AllowUnsignedInstallers } 'Windows publisher'
    $fakeSignature.SignerCertificate.Thumbprint = $env:BUILDFINCH_WINDOWS_THUMBPRINT
    $fakeSignature.TimeStamperCertificate = $null
    Assert-Refused { Get-WindowsPublisher 'sample.msi' } 'Windows publisher'
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Test Publisher', $testSigner, [Security.Cryptography.HashAlgorithmName]::SHA256)
    $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-1),[DateTimeOffset]::UtcNow.AddMinutes(1))
    try {
        $env:BUILDFINCH_WINDOWS_THUMBPRINT = $certificate.Thumbprint
        $fakeSignature = @{Status='Valid';SignerCertificate=$certificate;TimeStamperCertificate='present'}
        $expected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($certificate.RawData))
        Assert-SecurityResult ((Get-WindowsPublisher 'sample.msi') -ceq $expected) 'pin SHA-256 of the validated Windows certificate'
    } finally { $certificate.Dispose() }

    $env:BUILDFINCH_CURRENT = "$dir/current.msi"
    $env:BUILDFINCH_OLD = "$dir/previous.msi"
    # Capture the native argument list before replacing the rollback operations below.
    & {
        $env:BUILDFINCH_LOG_REMOVE = "$dir/remove trace.log"
        $env:BUILDFINCH_LOG_RESTORE = "$dir/restore trace.log"
        $env:BUILDFINCH_LOG_FALLBACK = "$dir/fallback trace.log"
        $remove = (Get-BuildFinchMsiArguments '/x' $env:BUILDFINCH_CURRENT) -join ' '
        $restore = (Get-BuildFinchMsiArguments '/i' $env:BUILDFINCH_OLD) -join ' '
        $fallback = (Get-BuildFinchMsiArguments '/i' $env:BUILDFINCH_CURRENT) -join ' '
        Assert-SecurityResult ($remove.EndsWith('/passive /L*V "' + $env:BUILDFINCH_LOG_REMOVE + '"') -and
            $restore.EndsWith('/L*V "' + $env:BUILDFINCH_LOG_RESTORE + '"') -and
            $fallback.EndsWith('/L*V "' + $env:BUILDFINCH_LOG_FALLBACK + '"')) 'separate quoted rollback traces'
        $env:BUILDFINCH_LOG_RESTORE = $null
        $session = Get-BuildFinchMsiArguments '/i' $env:BUILDFINCH_OLD
        Assert-SecurityResult ($session -notcontains '/L*V') 'no rollback trace in session-only mode'
    }
    [IO.File]::WriteAllText($env:BUILDFINCH_CURRENT,'current')
    [IO.File]::WriteAllText($env:BUILDFINCH_OLD,'previous')
    $env:BUILDFINCH_CURRENT_HASH = (Get-FileHash $env:BUILDFINCH_CURRENT).Hash
    $env:BUILDFINCH_OLD_HASH = (Get-FileHash $env:BUILDFINCH_OLD).Hash
    function Test-BuildFinchInstalled { return $installed }
    $calls = [Collections.Generic.List[string]]::new()
    function Invoke-BuildFinchMsi([string]$Action, [string]$Path) {
        $calls.Add("$Action $(Split-Path $Path -Leaf)")
        if ($Action -eq '/x') { return $uninstall }
        if ($Path -eq $env:BUILDFINCH_CURRENT) { return $fallback }
        if ($install -eq -1) { throw 'Simulated setup launch failure' }
        return $install
    }
    function Test-RollbackResult($Expected,$Order) {
        $calls.Clear()
        $result = Invoke-BuildFinchRollback
        Assert-SecurityResult ($result -eq $Expected -and ($calls -join ',') -eq $Order) "rollback $Expected $Order"
    }
    $installed = $false
    $uninstall = $install = $fallback = 0
    Test-RollbackResult 'Blocked' ''
    $installed = @('unexpected output',$false)
    Test-RollbackResult 'Blocked' ''
    $installed = $true
    foreach ($pair in @(@($env:BUILDFINCH_CURRENT,'current'),@($env:BUILDFINCH_OLD,'previous'))) {
        [IO.File]::WriteAllText($pair[0],'changed')
        Test-RollbackResult 'Blocked' ''
        [IO.File]::WriteAllText($pair[0],$pair[1])
    }
    $uninstall = 1602
    Test-RollbackResult 'RemovalFailed' '/x current.msi'
    $uninstall = 0
    Test-RollbackResult 'Restored' '/x current.msi,/i previous.msi'
    $install = 1603
    Test-RollbackResult 'Reinstalled' '/x current.msi,/i previous.msi,/i current.msi'
    $install = -1
    Test-RollbackResult 'Reinstalled' '/x current.msi,/i previous.msi,/i current.msi'
    $fallback = 1602
    Test-RollbackResult 'ReinstallFailed' '/x current.msi,/i previous.msi,/i current.msi'
} finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name,$original[$name]) }
    $testSigner.Dispose()
    $work.Delete($true)
}
