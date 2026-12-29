# Offline workflow tests. No keys, signing tools or network calls.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Signing.ps1"
function Assert-Result([bool]$Condition, [string]$Name) {
    if (!$Condition) { throw "Failed $Name" }
    Write-Output "Passed $Name"
}
function Assert-Stopped([scriptblock]$Operation, [string]$Message) {
    try { & $Operation } catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        Write-Output "Passed rejection of $Message"
        return
    }
    throw "Expected signing to stop for $Message"
}
$commands = [Collections.Generic.List[string]]::new()
$receipt = '{"status":"Accepted","id":"test"}'
$failTool = ''
function Invoke-ReleaseTool([string]$Tool, [string[]]$Arguments) {
    $commands.Add("$Tool $($Arguments -join ' ')")
    if ($Tool -eq $failTool) { throw 'simulated tool failure' }
    if ($Arguments[0] -eq '--synthesize') {
        $name = Split-Path $Arguments[2] -Leaf
        Set-Content -LiteralPath $Arguments[-1] -Value ('<installer-gui-script><options/><pkg-ref id="org.buildfinch.desktop">#' + $name + '</pkg-ref></installer-gui-script>')
    }
    if ($Arguments[0] -eq 'notarytool') { return $receipt }
}
$signer = '1' * 40
$config = @{ Tool = 'signtool'; Thumbprint = $signer }
function Get-AuthenticodeSignature([string]$LiteralPath) {
    return @{ Status = 'Valid'; TimeStamperCertificate = 'timestamp'; SignerCertificate = @{ Thumbprint = $signer } }
}
foreach ($name in 'BuildFinch.dll','BuildFinch.exe','BuildFinch.msi') {
    $commands.Clear()
    Set-WindowsSignature $name $config
    Assert-Result ($commands.Count -eq 2 -and $commands[0] -like "signtool sign /sha1 $signer /fd SHA256 /tr * /td SHA256 $name" -and
        $commands[1] -eq "signtool verify /pa /all /tw $name") "timestamp and verify $name"
}
$signer = '2' * 40
Assert-Stopped { Set-WindowsSignature 'BuildFinch.exe' $config } 'unexpected Windows signature'
$failTool = 'signtool'
Assert-Stopped { Set-WindowsSignature 'BuildFinch.msi' $config } 'simulated tool failure'
$failTool = ''
$application = 'Developer ID Application: Example (A123456789)'
$installer = 'Developer ID Installer: Example (A123456789)'
$staging = [IO.Directory]::CreateTempSubdirectory()
try {
    $app = "$($staging.FullName)/BuildFinch.app"
    $output = "$($staging.FullName)/BuildFinch.pkg"
    New-Item -ItemType Directory -Force "$app/Contents/MacOS" | Out-Null
    New-Item -ItemType File "$app/Contents/MacOS/libTest.dylib" | Out-Null
    function Test-MacRelease([string]$Arch = 'arm64') {
        $commands.Clear()
        New-SignedMacPackage $app '3.0.0' $output $application $installer 'example' -Architecture $Arch
    }
    Test-MacRelease
    Assert-Result ($commands[0] -like 'codesign *--timestamp --options runtime *libTest.dylib' -and
        $commands[1] -like "codesign *--entitlements *Entitlements.plist $app" -and
        $commands[2] -like 'codesign --verify --deep --strict *') 'nested signing before app verification'
    $scripts = Join-Path $staging.FullName 'scripts'
    Assert-Result ((Get-FileHash "$scripts/postinstall").Hash -eq (Get-FileHash "$PSScriptRoot/macos/postinstall").Hash) 'signed Mac package stages launch hook'
    Assert-Result ($commands[3] -like "pkgbuild *--identifier org.buildfinch.desktop --version 3.0.0 --install-location /Applications --scripts $scripts *" -and
        $commands[4] -like 'productbuild --synthesize --package *BuildFinch-arm64.pkg *Distribution.xml' -and
        $commands[5] -like "productbuild --distribution *Distribution.xml --package-path * --resources *Resources --sign $installer --timestamp *" -and
        $commands[6] -eq "pkgutil --check-signature $output") 'Mac installer signature and upgrade identity'
    $presentation = ([xml](Get-Content "$($staging.FullName)/Distribution.xml" -Raw)).DocumentElement
    Assert-Result ($presentation.welcome.file -eq 'Welcome.rtf' -and $presentation.title -eq 'BuildFinch 3.0.0' -and
        $presentation.options.hostArchitectures -eq 'arm64' -and $presentation.'pkg-ref'.InnerText -eq '#BuildFinch-arm64.pkg' -and
        $presentation.'volume-check'.'allowed-os-versions'.'os-version'.min -eq '15.0' -and
        (Get-Content "$($staging.FullName)/Resources/Welcome.rtf" -Raw).Contains('Install BuildFinch 3.0.0')) 'signed Mac installer welcome and component reference'
    Assert-Result ($commands[7] -like 'xcrun notarytool submit *--keychain-profile example --wait --output-format json' -and
        $commands[8] -eq "xcrun stapler staple $output" -and $commands[9] -eq "xcrun stapler validate $output" -and
        $commands[10] -like 'spctl --assess --type install *') 'notarize, staple, validate and assess'
    Test-MacRelease 'x86_64'
    $intel = ([xml](Get-Content "$($staging.FullName)/Distribution.xml" -Raw)).DocumentElement
    Assert-Result ($intel.options.hostArchitectures -eq 'x86_64' -and $intel.'pkg-ref'.InnerText -eq '#BuildFinch-x86_64.pkg') 'Intel Mac installer architecture and component'
    $receipt = '{"status":"Invalid","id":"test"}'
    Assert-Stopped { Test-MacRelease } 'Notarization failed'
    Assert-Result ($commands.Count -eq 8) 'no staple after rejection'
    $failTool = 'codesign'
    Assert-Stopped { Test-MacRelease } 'simulated tool failure'
    Assert-Result ($commands.Count -eq 1) 'no packaging after signing error'
    $installer = 'Developer ID Installer: Other (B123456789)'
    Assert-Stopped { Test-MacRelease } 'matching Developer ID'
} finally {
    $staging.Delete($true)
}
