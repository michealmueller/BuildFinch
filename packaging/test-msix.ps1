# Offline checks for the Store-only package. Uses no Partner Center credentials.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/store-assistant.ps1"
$lines = @('## 4.1.2 Latest','- Current','## 4.1.1 Previous','- Previous','## 4.1.0 Base','- Base')
if ((Get-SubmissionNotes $lines $null '4.1.2') -cne '- Current' -or
    (Get-SubmissionNotes $lines '4.1.0' '4.1.2') -cne (('- Current','- Previous') -join [Environment]::NewLine)) {
    throw 'Unexpected Store submission notes.'
}
Write-Output 'Passed Store notes with and without a baseline.'
$name = 'BuildFinch-4.1.2-win-x64.msix'
$digest = 'sha256:' + ('a' * 64)
Assert-StoreArtifact @{name=$name; digest=$digest} $name $digest
$retry = @{name='BuildFinch-4.1.2-win-x64-attempt-2.msix'; digest=$digest}
Assert-StoreArtifact @(@{name=$name; digest='stale'}, $retry) $name $digest
foreach ($bad in @(@{name=$name; digest='stale'}, @{name='other.msix'; digest=$digest})) {
    try { Assert-StoreArtifact $bad $name $digest; throw 'Accepted mismatched Store package' }
    catch { if ($_.Exception.Message -ne 'Store job and release disagree.') { throw } }
}
Write-Output 'Passed Store artifact verification for initial and retried jobs.'
$dir = [IO.Directory]::CreateTempSubdirectory('buildfinch-msix-')
try {
    $folder = $dir.FullName
    $dir.CreateSubdirectory('Assets') | Out-Null
    foreach ($file in 'BuildFinch.exe','BuildFinch.dll','coreclr.dll','BuildFinch-LICENSE.txt',
        'Assets/StoreLogo.png','Assets/Square44x44Logo.png','Assets/Square150x150Logo.png') {
        Set-Content -LiteralPath "$folder/$file" 'fixture'
    }
    $template = [xml](Get-Content "$PSScriptRoot/AppxManifest.xml" -Raw)
    $template.Package.Identity.Name = 'Example.BuildFinch'
    $template.Package.Identity.Publisher = 'CN=Example'
    $template.Package.Identity.Version = '4.1.2.0'
    $template.Package.Properties.PublisherDisplayName = 'Example & Co'
    $template.Save("$folder/AppxManifest.xml")
    $runtime = "$folder/BuildFinch.runtimeconfig.json"
    Set-Content $runtime '{"runtimeOptions":{"configProperties":{"BuildFinch.Store":true}}}'
    $expected = @{
        Layout=$folder; Version='4.1.2'; IdentityName='Example.BuildFinch'
        Publisher='CN=Example'; PublisherDisplayName='Example & Co'
    }
    Assert-StoreLayout @expected
    function Confirm-StoreRejection([hashtable]$Arguments, [string]$Reason) {
        try { Assert-StoreLayout @Arguments }
        catch {
            if ($_.Exception.Message -notlike "*$Reason*") { throw }
            return
        }
        throw "Expected MSIX validation failure for $Reason"
    }
    # A Linux packaging ID must never become the Store package or application ID.
    foreach ($linuxId in 'org.buildfinch.desktop','io.github.michealmueller.BuildFinch') {
        $template.Package.Identity.Name = $linuxId
        $template.Save("$folder/AppxManifest.xml")
        Confirm-StoreRejection $expected 'MSIX identity mismatch'
        $template.Package.Identity.Name = $expected.IdentityName
        $template.Package.Applications.Application.Id = $linuxId
        $template.Save("$folder/AppxManifest.xml")
        Confirm-StoreRejection $expected 'Unexpected MSIX app'
        $template.Package.Applications.Application.Id = 'BuildFinch'
    }
    $template.Save("$folder/AppxManifest.xml")
    Assert-StoreLayout @expected
    foreach ($key in 'Version','IdentityName','Publisher','PublisherDisplayName') {
        $wrong = $expected.Clone()
        $wrong[$key] += '.other'
        Confirm-StoreRejection $wrong 'MSIX identity mismatch'
    }
    Set-Content $runtime '{"runtimeOptions":{"configProperties":{"BuildFinch.Store":false}}}'
    Confirm-StoreRejection $expected 'Store update mode missing'
    Set-Content $runtime '{"runtimeOptions":{"configProperties":{}}}'
    Confirm-StoreRejection $expected 'Store update mode missing'
    $template.Package.Applications.Application.Executable = 'Other.exe'
    $template.Save("$folder/AppxManifest.xml")
    Confirm-StoreRejection $expected 'Unexpected MSIX app'
    Write-Output 'Passed Store package layout, identity, executable and updater checks.'
} finally { $dir.Delete($true) }
