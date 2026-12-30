# Structural package tests on Windows. These never install the application.
param([string]$UpgradeFrom, [string]$OutputDirectory = 'dist', [switch]$SignUpdates, [switch]$AllowUnsignedInstallers,
      [switch]$CheckPublishers)
. "$PSScriptRoot/ReleaseChecks.ps1"
. "$PSScriptRoot/UpdateManifest.ps1"
. "$PSScriptRoot/Presentation.ps1"
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:DOTNET_ROOT="$env:ProgramFiles\dotnet"
$env:Path="$env:DOTNET_ROOT;$env:Path"
$env:DOTNET_ROLL_FORWARD='Major'
$tools=Join-Path $PSScriptRoot 'bin'
$mac="$tools/mac/macospkg.exe"
$work = (New-Item -ItemType Directory -Path (Join-Path $tools ([guid]::NewGuid().ToString('N')))).FullName
Push-Location (Split-Path $PSScriptRoot)
try {
    $version = ([xml](Get-Content src/BuildFinch/BuildFinch.csproj -Raw)).Project.PropertyGroup.Version
    $licenseName = 'BuildFinch-LICENSE.txt'
    $licenseHash = (Get-FileHash -LiteralPath LICENSE -Algorithm SHA256).Hash
    $out = (Resolve-Path -LiteralPath $OutputDirectory).Path
    $base = "$out/$(Get-PackageStem $version)"
    & "$PSScriptRoot/test-installer-dialogs.ps1" -Path "$base-win-x64.msi"
    & "$tools/wix.exe" msi decompile "$base-win-x64.msi" -x "$work/windows" -o "$work/installer.wxs"
    $installer = [xml](Get-Content "$work/installer.wxs" -Raw)
    $files = $installer.SelectNodes("//*[local-name()='File']")
    if ($installer.Wix.Package.Version -ne $version -or !$installer.Wix.Package.MajorUpgrade -or
        !$installer.SelectSingleNode("//*[local-name()='Shortcut' and @Directory='ProgramMenuFolder' and @Name='BuildFinch']")) {
        throw 'Missing MSI version, upgrade rule or Start menu entry.'
    }
    $package = $installer.Wix.Package
    $progress = $installer.SelectSingleNode("//*[local-name()='Dialog' and @Id='SignatureProgress' and @Modeless='yes']")
    $confirm = $installer.SelectSingleNode("//*[local-name()='Dialog' and @Id='ConfirmStop']")
    $show = $installer.SelectSingleNode("//*[local-name()='InstallUISequence']/*[@Dialog='SignatureProgress']")
    Export-SetupBanner "$work/expected.bmp"
    if (!$progress -or !$confirm -or $show.Before -ne 'ExecuteAction' -or
        !$progress.SelectSingleNode("*[@Type='Bitmap' and @Text='SignatureBanner']") -or
        !$progress.SelectSingleNode("*[@Id='Heading' and contains(@Text,'[ProductVersion]')]") -or
        !$progress.SelectSingleNode("*[@Id='Launch' and @HideCondition='BUILDFINCH_NO_LAUNCH']") -or
        !$progress.SelectSingleNode("*[@Type='ProgressBar']/*[@Event='SetProgress' and @Attribute='Progress']") -or
        !$progress.SelectSingleNode("*[@Cancel='yes']/*[@Event='SpawnDialog' and @Value='ConfirmStop']") -or
        !$confirm.SelectSingleNode("*[@Default='yes' and @Cancel='yes']/*[@Event='EndDialog' and @Value='Return']") -or
        !$confirm.SelectSingleNode("*[@Id='Stop']/*[@Event='EndDialog' and @Value='Exit']") -or
        (Get-FileHash "$work/windows/Binary/SignatureBanner").Hash -ne (Get-FileHash "$work/expected.bmp").Hash) {
        throw 'Invalid Signature artwork, installer progress or cancel confirmation.'
    }
    # WiX 5 may report the wrong Schedule on decompile. Inspect the compiled action sequence.
    $windowsInstaller = New-Object -ComObject WindowsInstaller.Installer
    $database = $windowsInstaller.OpenDatabase((Resolve-Path "$base-win-x64.msi").Path, 0)
    # Type 18 runs the installed EXE. Async + Continue (192) detaches it from setup.
    $launch = $installer.SelectSingleNode("//*[local-name()='InstallUISequence']/*[@Action='OpenBuildFinch']")
    $view = $database.OpenView('SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = ''OpenBuildFinch''')
    try {
        $view.Execute()
        $action = $view.Fetch()
        if (!$action -or $action.IntegerData(1) -ne (18 + 192) -or $action.StringData(2) -ne 'BuildFinchExe' -or
            $action.StringData(3) -or $launch.OnExit -ne 'success' -or
            $installer.SelectNodes("//*[@Action='OpenBuildFinch']").Count -ne 1) {
            throw 'Expected a single successful UI exit to launch the installed app.'
        }
    } finally { $view.Close() }
    # Evaluate the compiled condition in an isolated MSI session without running any actions.
    $session = $windowsInstaller.OpenPackage((Resolve-Path "$base-win-x64.msi").Path, 1)
    try {
        $session.Property('UILevel') = '5'
        foreach ($property in 'Installed','REMOVE','REINSTALL','PATCH','BUILDFINCH_NO_LAUNCH') {
            $session.Property($property) = '1'
            if ($session.EvaluateCondition($launch.Condition) -ne 0) { throw "Launch should skip $property" }
            if ($session.EvaluateCondition($show.Condition) -ne [int]($property -eq 'BUILDFINCH_NO_LAUNCH')) {
                throw "Incorrect progress visibility for $property"
            }
            $session.Property($property) = ''
        }
        $session.Property('WIX_UPGRADE_DETECTED') = 'previous'
        if ($session.EvaluateCondition($launch.Condition) -ne 1) { throw 'Expected launch after interactive upgrade.' }
        if ($session.EvaluateCondition($show.Condition) -ne 1) { throw 'Missing interactive upgrade dialog.' }
        $session.Property('WIX_UPGRADE_DETECTED') = ''
        foreach ($level in 2,3,4,5) {
            $session.Property('UILevel') = "$level"
            if ($session.EvaluateCondition($launch.Condition) -ne [int]($level -eq 5)) { throw "Unexpected launch at UI level $level" }
            if ($session.EvaluateCondition($show.Condition) -ne [int]($level -eq 5)) { throw "Incorrect progress at UI level $level" }
        }
    } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($session) }
    Write-Output 'Windows Signature banner, progress, cancellation and launch conditions verified.'
    $view = $database.OpenView('SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`')
    $sequence = @{}
    try {
        $view.Execute()
        while ($row = $view.Fetch()) { $sequence[$row.StringData(1)] = $row.IntegerData(2) }
    } finally { $view.Close() }
    if (!$sequence.InstallInitialize -or $sequence.RemoveExistingProducts -le $sequence.InstallInitialize -or
        $sequence.RemoveExistingProducts -ge $sequence.ProcessComponents) { throw 'Unsafe MSI upgrade sequence.' }
    if ($package.UpgradeCode -ne '{E728CDBB-3C17-4E3B-900C-C9238B492554}' -or
        !$package.MajorUpgrade.DowngradeErrorMessage -or
        !$installer.SelectSingleNode("//*[local-name()='StandardDirectory' and @Id='ProgramFiles64Folder']/*[@Id='INSTALLFOLDER' and @Name='BuildFinch']") -or
        $installer.SelectSingleNode("//*[local-name()='RemoveFolder' or local-name()='RemoveFile' or @Id='LocalAppDataFolder' or @Id='AppDataFolder']")) {
        throw 'Windows upgrade identity or user data policy changed.'
    }
    if ($UpgradeFrom) {
        if ($UpgradeFrom -notmatch '^\d+\.\d+\.\d+$' -or [version]$version -le [version]$UpgradeFrom) { throw 'Expected an older version.' }
        & "$tools/wix.exe" msi decompile "$out/$(Get-PackageStem $UpgradeFrom)-win-x64.msi" -o "$work/previous.wxs"
        $previous = ([xml](Get-Content "$work/previous.wxs" -Raw)).Wix.Package
        if ($previous.Version -ne $UpgradeFrom -or $previous.UpgradeCode -ne $package.UpgradeCode -or
            $previous.ProductCode -eq $package.ProductCode -or $previous.Manufacturer -ne $package.Manufacturer) {
            throw 'The previous MSI is not a compatible major upgrade source.'
        }
        Write-Output "Windows upgrade metadata verified from $UpgradeFrom to $version."
    }
    foreach ($file in $files) {
        if (!(Test-Path -LiteralPath "$work/windows/File/$($file.Id)" -PathType Leaf)) { throw "Missing $($file.Name)" }
        if ($file.Name -match '^\.env|\.pdb$|\.key$|\.pfx$|^BuildFinch\.Api') { throw "Unexpected $($file.Name)" }
    }
    if (!$installer.SelectSingleNode("//*[local-name()='Shortcut' and @Directory='ProgramMenuFolder' and @Icon='BuildFinch.ico']") -or
        !$installer.SelectSingleNode("//*[local-name()='Property' and @Id='ARPPRODUCTICON' and @Value='BuildFinch.ico']") -or
        (Get-FileHash "$work/windows/Icon/BuildFinch.ico").Hash -ne (Get-FileHash src/BuildFinch/BuildFinch.ico).Hash) {
        throw 'The Windows installer must use the current desktop icon for the shortcut and installed apps entry.'
    }
    foreach ($name in 'BuildFinch.exe','BuildFinch.dll','coreclr.dll','Avalonia.Controls.dll','BuildFinch.runtimeconfig.json') {
        if ($files.Name -notcontains $name) { throw "Missing $name" }
    }
    $licenseFile = @($files | Where-Object Name -eq $licenseName)
    if ($licenseFile.Count -ne 1 -or (Get-FileHash -LiteralPath "$work/windows/File/$($licenseFile[0].Id)").Hash -ne $licenseHash) {
        throw 'The Windows installer must include the current BuildFinch license.'
    }
    Write-Output "Windows $version MSI verified ($($files.Count) files)."
    foreach ($target in 'arm64','x64') {
        $arch = if ($target -eq 'arm64') { 'arm64' } else { 'x86_64' }
        $cpu = if ($target -eq 'arm64') { 0x0100000c } else { 0x01000007 }
        $pkg = "$base-osx-$target.pkg"
        & $mac expand --verify $pkg "$work/$target-product"
        $presentation = ([xml](Get-Content "$work/$target-product/Distribution" -Raw)).DocumentElement
        $welcome = Get-Content "$work/$target-product/Resources/Welcome.rtf" -Raw
        if ($presentation.welcome.file -ne 'Welcome.rtf' -or $presentation.title -ne "BuildFinch $version" -or
            $presentation.options.hostArchitectures -ne $arch -or
            $presentation.'volume-check'.'allowed-os-versions'.'os-version'.min -ne '15.0' -or
            !$welcome.Contains("Install BuildFinch $version") -or
            !$welcome.Contains([Convert]::ToHexString([IO.File]::ReadAllBytes($signatureImage)))) {
            throw "Invalid Signature welcome or system requirements for $arch."
        }
        $info = (& $mac info $pkg) -join "`n"
        $list = (& $mac list -l $pkg) -join "`n"
        if ($UpgradeFrom) {
            $oldInfo = (& $mac info "$out/$(Get-PackageStem $UpgradeFrom)-osx-$target.pkg") -join [Environment]::NewLine
            # Before 3.3 the package had a vendor-specific identifier and the same app path.
            $identity = if ([version]$UpgradeFrom -lt [version]'3.3.0') { 'Identifier:\s+[a-z0-9.-]+\.buildfinch\s' } else { 'Identifier:\s+org\.buildfinch\.desktop\s' }
            if ($oldInfo -notmatch $identity -or $oldInfo -notmatch 'Install location:\s+/Applications' -or
                $oldInfo -notmatch "Version:\s+$([regex]::Escape($UpgradeFrom))\s" -or $oldInfo -notmatch "Architectures:\s+$arch") {
                throw 'Incompatible Mac upgrade source.'
            }
        }
        if ($info -notmatch 'Identifier:\s+org\.buildfinch\.desktop\s' -or
            $info -notmatch "Version:\s+$([regex]::Escape($version))\s" -or $info -notmatch "Architectures:\s+$arch" -or $info -notmatch 'Install location:\s+/Applications' -or
            $list -notmatch '(?m)^-rwxr-xr-x .+Contents/MacOS/BuildFinch$') { throw "Invalid $arch installer" }
        $scripts = (& $mac list --scripts -l $pkg) -join "`n"
        & $mac extract --scripts --component "BuildFinch-$arch.pkg" $pkg "$work/$target-scripts"
        if ($scripts -notmatch '(?m)^-rwxr-xr-x .+/postinstall$' -or
            (Get-FileHash "$work/$target-scripts/postinstall").Hash -ne (Get-FileHash "$PSScriptRoot/macos/postinstall").Hash) {
            throw "Missing or invalid $arch postinstall launch hook."
        }
        & $mac extract --verify --component "BuildFinch-$arch.pkg" $pkg "$work/$target"
        $contents="$work/$target/BuildFinch.app/Contents"
        if ((Get-FileHash -LiteralPath "$contents/Resources/$licenseName").Hash -ne $licenseHash) {
            throw "Incorrect BuildFinch license in the $arch package."
        }
        foreach ($name in 'Info.plist','Resources/BuildFinch.icns','_CodeSignature/CodeResources','MacOS/libAvaloniaNative.dylib','MacOS/libSkiaSharp.dylib','MacOS/libHarfBuzzSharp.dylib') {
            if (!(Test-Path -LiteralPath "$contents/$name")) { throw "Missing $name" }
        }
        if ((Get-Content "$contents/Info.plist" -Raw) -notlike "*<string>$version</string>*") { throw "Wrong app version" }
        if ((Get-Content "$contents/Info.plist" -Raw) -notlike '*<string>org.buildfinch.desktop</string>*') { throw 'Mac bundle ID changed.' }
        $binary = [IO.BinaryReader]::new([IO.File]::OpenRead("$contents/MacOS/BuildFinch"))
        try {
            if ($binary.ReadUInt32() -ne 0xfeedfacfu -or $binary.ReadUInt32() -ne $cpu) { throw "Wrong Mach-O architecture" }
            if ($binary.BaseStream.Length -lt 50MB) { throw 'Missing bundled runtime' }
        } finally { $binary.Dispose() }
        Write-Output "Mac $arch $version package and executable verified."
    }
    $linux = "$base-linux-x64.tar.gz"
    $file = [IO.File]::OpenRead((Resolve-Path $linux).Path)
    $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionMode]::Decompress)
    $reader = [System.Formats.Tar.TarReader]::new($gzip)
    $names = @()
    try {
        while ($entry = $reader.GetNextEntry()) {
            if ($entry.Name -notlike 'BuildFinch/*' -or $entry.Name -match '\.env|\.key$|\.pfx$|BuildFinch\.Api|\.\./') {
                throw "Unexpected Linux payload $($entry.Name)"
            }
            if ($entry.Name -eq "BuildFinch/$licenseName" -and
                (!$entry.DataStream -or (Get-FileHash -InputStream $entry.DataStream).Hash -ne $licenseHash)) {
                throw 'Incorrect BuildFinch license in the Linux archive.'
            }
            if ($entry.Name -eq 'BuildFinch/BuildFinch') {
                $bytes = [byte[]]::new(20)
                $entry.DataStream.ReadExactly($bytes)
                if (!($entry.Mode -band [IO.UnixFileMode]::UserExecute) -or [Convert]::ToHexString($bytes,0,5) -ne '7F454C4602' -or
                    [BitConverter]::ToUInt16($bytes,18) -ne 62 -or $entry.Length -lt 50MB) { throw 'Invalid Linux x64 executable' }
                # The Linux single-file host embeds the runtime. Check the bundle manifest at EOF.
                $tail = [byte[]]::new(131072)
                $remaining = $entry.Length - $bytes.Length
                while ($remaining -gt $tail.Length) {
                    $size = [int][Math]::Min([long]$tail.Length, [long]($remaining - $tail.Length))
                    $entry.DataStream.ReadExactly($tail, 0, $size)
                    $remaining -= $size
                }
                $entry.DataStream.ReadExactly($tail)
                $manifest = [Text.Encoding]::ASCII.GetString($tail)
                foreach ($assembly in 'BuildFinch.dll','Avalonia.Controls.dll','System.Private.CoreLib.dll','BuildFinch.runtimeconfig.json') {
                    if (!$manifest.Contains($assembly)) { throw "Missing bundled $assembly" }
                }
            }
            $names += $entry.Name
        }
    } finally { $reader.Dispose() }
    foreach ($name in 'BuildFinch','libSkiaSharp.so','libHarfBuzzSharp.so',$licenseName,'DnsClient-LICENSE.txt') {
        if ($names -notcontains "BuildFinch/$name") { throw "Missing Linux $name" }
    }
    Write-Output "Linux x64 $version archive verified."
    Write-Output 'Verified the BuildFinch license in all four packages.'
    Get-FileHash "$base-win-x64.msi","$base-osx-arm64.pkg","$base-osx-x64.pkg",$linux |
        ForEach-Object { "$($_.Hash)  $(Split-Path $_.Path -Leaf)" } |
        Set-Content -LiteralPath "$out/SHA256SUMS.txt" -Encoding ascii
    $pins = $null
    if ($SignUpdates -or $CheckPublishers) {
        $previous = ([xml](Get-Content src/BuildFinch/BuildFinch.csproj -Raw)).Project.PropertyGroup.PreviousRelease
        if ((Test-CompatibleRelease $previous) -and $UpgradeFrom -ne $previous) { throw 'Verify upgrades from the configured rollback release before signing.' }
        $pins = Get-ReleasePublishers $out $version -AllowUnsignedInstallers:$AllowUnsignedInstallers
        foreach ($item in $files | Where-Object { $_.Name -in 'BuildFinch.exe','BuildFinch.dll' }) {
            $publisher = Get-WindowsPublisher "$work/windows/File/$($item.Id)" -AllowUnsignedInstallers:$AllowUnsignedInstallers
            if ($publisher -ne $pins['win-x64']) { throw 'Application and MSI publishers must match.' }
        }
    }
    Write-UpdateManifest -Directory $out -Version $version -SignUpdates:$SignUpdates -Pins $pins
    if ($SignUpdates) { Write-Output 'Signed and verified updates.json.sig.' }
    Write-Output "Local release feed and checksums created for $version."
} finally { Pop-Location }
