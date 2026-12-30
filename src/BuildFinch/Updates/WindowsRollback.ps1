# Embedded in the desktop client. This worker runs as the original user after the app exits.
$ErrorActionPreference = 'Stop'
function Get-BuildFinchMsiArguments([string]$Action, [string]$Path) {
    $arguments = @($Action, ('"' + $Path + '"'), '/norestart')
    if ($Action -eq '/x') { $arguments += '/passive' }
    $trace = if ($Action -eq '/x') { $env:BUILDFINCH_LOG_REMOVE }
        elseif ($Path -eq $env:BUILDFINCH_OLD) { $env:BUILDFINCH_LOG_RESTORE }
        else { $env:BUILDFINCH_LOG_FALLBACK }
    if ($trace) { $arguments += @('/L*V', ('"' + $trace + '"')) }
    return $arguments
}

function Invoke-BuildFinchMsi([string]$Action, [string]$Path) {
    $arguments = Get-BuildFinchMsiArguments $Action $Path
    $msi = Join-Path ([Environment]::SystemDirectory) 'msiexec.exe'
    return (Start-Process -FilePath $msi -ArgumentList $arguments -PassThru -Wait).ExitCode
}

function Test-BuildFinchInstalled([string]$Path) {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($Path,0)
    $view = $database.OpenView('SELECT `Property`, `Value` FROM `Property`')
    $properties = @{}
    try {
        [void]$view.Execute()
        while ($row = $view.Fetch()) { $properties[$row.StringData(1)] = $row.StringData(2) }
    } finally { [void]$view.Close() }
    $code = $properties.ProductCode
    return $properties.UpgradeCode -eq '{E728CDBB-3C17-4E3B-900C-C9238B492554}' -and
        $properties.ProductVersion -eq $env:BUILDFINCH_VERSION -and $installer.ProductState($code) -eq 5 -and
        $installer.ProductInfo($code, 'VersionString') -eq $env:BUILDFINCH_VERSION
}

function Invoke-BuildFinchRollback {
    # Hold both files read-only through the entire transaction. Verify the bytes again
    # after the original process releases its handles and before removing anything.
    $current = [IO.File]::OpenRead($env:BUILDFINCH_CURRENT)
    try {
        $previous = [IO.File]::OpenRead($env:BUILDFINCH_OLD)
        try {
            if ((Get-FileHash -InputStream $current -Algorithm SHA256).Hash -ne $env:BUILDFINCH_CURRENT_HASH -or
                (Get-FileHash -InputStream $previous -Algorithm SHA256).Hash -ne $env:BUILDFINCH_OLD_HASH) { return 'Blocked' }
            $matchesInstallation = Test-BuildFinchInstalled $env:BUILDFINCH_CURRENT
            if ($matchesInstallation -isnot [bool] -or !$matchesInstallation) { return 'Blocked' }
            $removed = Invoke-BuildFinchMsi '/x' $env:BUILDFINCH_CURRENT
            if ($removed -notin 0,3010) { return 'RemovalFailed' }
            try {
                if ((Invoke-BuildFinchMsi '/i' $env:BUILDFINCH_OLD) -in 0,3010) { return 'Restored' }
            } catch { } # A failed launch also needs recovery.
            if ((Invoke-BuildFinchMsi '/i' $env:BUILDFINCH_CURRENT) -in 0,3010) { return 'Reinstalled' }
            return 'ReinstallFailed'
        } finally { $previous.Dispose() }
    } finally { $current.Dispose() }
}

if ($MyInvocation.InvocationName -ne '.') {
    $result = 'Blocked'
    try {
        $parent = Get-Process -Id ([int]$env:BUILDFINCH_PARENT) -ErrorAction SilentlyContinue
        if ($parent -and !$parent.WaitForExit(30000)) { throw 'BuildFinch is still running.' }
        if (Get-Process -Name BuildFinch -ErrorAction SilentlyContinue) { throw 'BuildFinch was relaunched.' }
        $result = Invoke-BuildFinchRollback
    } catch { $result = 'CheckInstallation' }
    $folder = Split-Path -Parent $env:BUILDFINCH_CURRENT
    [IO.File]::WriteAllText((Join-Path $folder 'rollback-result.txt'), $result)
    if ($result -notin 'Restored','Reinstalled') {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show("Rollback did not complete. Check which version is installed. If needed, run the verified current installer in $folder.",'BuildFinch recovery')
    }
}
