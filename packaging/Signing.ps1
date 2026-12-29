. "$PSScriptRoot/Presentation.ps1"
# A failed signing, verification or notarization command aborts the release.
function Invoke-ReleaseTool([string]$Tool, [string[]]$Arguments) {
    & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Tool failed ($LASTEXITCODE)." }
}

function Get-WindowsSigningConfig {
    $id = $env:BUILDFINCH_WINDOWS_THUMBPRINT
    if ($id -notmatch '^[0-9a-fA-F]{40}$') { throw 'Set BUILDFINCH_WINDOWS_THUMBPRINT to a signing certificate thumbprint.' }
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$id" -ErrorAction Stop
    if (!$cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date) -or
        $cert.EnhancedKeyUsageList.ObjectId -notcontains '1.3.6.1.5.5.7.3.3') {
        throw 'A valid code signing certificate with its private key is required.'
    }
    $tool = Get-ChildItem -Path "$([Environment]::GetFolderPath('ProgramFilesX86'))\Windows Kits\10\bin\*\x64\signtool.exe" |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (!$tool) { throw 'Install the Windows SDK with SignTool.' }
    return @{ Tool = $tool.FullName; Thumbprint = $id }
}

function Set-WindowsSignature([string]$Path, [hashtable]$Config) {
    Invoke-ReleaseTool $Config.Tool @('sign','/sha1',$Config.Thumbprint,'/fd','SHA256','/tr','http://timestamp.digicert.com','/td','SHA256',$Path)
    Invoke-ReleaseTool $Config.Tool @('verify','/pa','/all','/tw',$Path)
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
        $signature.SignerCertificate.Thumbprint -ne $Config.Thumbprint) { throw 'Invalid or unexpected Windows signature.' }
}

function New-SignedMacPackage([string]$App, [string]$Version, [string]$Output, [string]$ApplicationIdentity,
    [string]$InstallerIdentity, [string]$KeychainProfile,
    [Parameter(Mandatory)][ValidateSet('arm64','x86_64')][string]$Architecture) {
    if ($ApplicationIdentity -notmatch '^Developer ID Application: .+ \(([A-Z0-9]{10})\)$' -or
        [string]::IsNullOrWhiteSpace($KeychainProfile)) { throw 'Provide the Developer ID Application identity and notarytool profile.' }
    $team = $Matches[1]
    if ($InstallerIdentity -notmatch "^Developer ID Installer: .+ \($team\)$") { throw 'Use matching Developer ID Installer and Application teams.' }
    $sign = @('--force','--timestamp','--options','runtime','--sign',$ApplicationIdentity)
    foreach ($library in Get-ChildItem -LiteralPath "$App/Contents/MacOS" -File) {
        if ($library.Extension -eq '.dylib' -or $library.Name -eq 'createdump') {
            Invoke-ReleaseTool codesign ($sign + $library.FullName)
        }
    }
    Invoke-ReleaseTool codesign ($sign + @('--entitlements',"$PSScriptRoot/Entitlements.plist",$App))
    Invoke-ReleaseTool codesign @('--verify','--deep','--strict','--verbose=2',$App)
    $component = Join-Path (Split-Path $Output) "BuildFinch-$Architecture.pkg"
    $scripts = (New-Item -ItemType Directory -Force (Join-Path (Split-Path $Output) 'scripts')).FullName
    Copy-Item -LiteralPath "$PSScriptRoot/macos/postinstall" -Destination $scripts
    if ($IsMacOS) { [IO.File]::SetUnixFileMode("$scripts/postinstall", [IO.UnixFileMode]493) }
    Invoke-ReleaseTool pkgbuild @('--component',$App,'--identifier','org.buildfinch.desktop',
        '--version',$Version,'--install-location','/Applications','--scripts',$scripts,$component)
    $work = Split-Path $Output
    $distribution = Join-Path $work 'Distribution.xml'
    Invoke-ReleaseTool productbuild @('--synthesize','--package',$component,$distribution)
    Set-MacPresentation $distribution $Version $Architecture
    Invoke-ReleaseTool productbuild @('--distribution',$distribution,'--package-path',$work,'--resources',"$work/Resources",
        '--sign',$InstallerIdentity,'--timestamp',$Output)
    Invoke-ReleaseTool pkgutil @('--check-signature',$Output)
    $json = Invoke-ReleaseTool xcrun @('notarytool','submit',$Output,'--keychain-profile',$KeychainProfile,'--wait','--output-format','json')
    $receipt = ($json -join [Environment]::NewLine) | ConvertFrom-Json -ErrorAction Stop
    if ($receipt.status -cne 'Accepted') { throw "Notarization failed for submission $($receipt.id)." }
    Invoke-ReleaseTool xcrun @('stapler','staple',$Output)
    Invoke-ReleaseTool xcrun @('stapler','validate',$Output)
    Invoke-ReleaseTool spctl @('--assess','--type','install','--verbose=2',$Output)
}
