# Embedded in the desktop client. This worker runs as the original user after the app exits.
$ErrorActionPreference = 'Stop'
function Invoke-QuantumOpsMsi([string]$Action, [string]$Path) {
    $arguments = @($Action, ('"' + $Path + '"'), '/norestart')
    if ($Action -eq '/x') { $arguments += '/passive' }
    $msi = Join-Path ([Environment]::SystemDirectory) 'msiexec.exe'
    return (Start-Process -FilePath $msi -ArgumentList $arguments -PassThru -Wait).ExitCode
}

function Test-QuantumOpsInstalled([string]$Path) {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($Path,0)
    $view = $database.OpenView('SELECT `Property`, `Value` FROM `Property`')
    $properties = @{}
    try {
        [void]$view.Execute()
        while ($row = $view.Fetch()) { $properties[$row.StringData(1)] = $row.StringData(2) }
    } finally { [void]$view.Close() }
    $code = $properties.ProductCode
    return $properties.UpgradeCode -eq '{54E54DFB-69A8-44BB-9D3F-E00FA44B831C}' -and
        $properties.ProductVersion -eq $env:QOPS_VERSION -and $installer.ProductState($code) -eq 5 -and
        $installer.ProductInfo($code, 'VersionString') -eq $env:QOPS_VERSION
}

function Invoke-QuantumOpsRollback {
    # Hold both files read-only through the entire transaction. Verify the bytes again
    # after the original process releases its handles and before removing anything.
    $current = [IO.File]::OpenRead($env:QOPS_CURRENT)
    try {
        $previous = [IO.File]::OpenRead($env:QOPS_OLD)
        try {
            if ((Get-FileHash -InputStream $current -Algorithm SHA256).Hash -ne $env:QOPS_CURRENT_HASH -or
                (Get-FileHash -InputStream $previous -Algorithm SHA256).Hash -ne $env:QOPS_OLD_HASH) { return 'Blocked' }
            $matchesInstallation = Test-QuantumOpsInstalled $env:QOPS_CURRENT
            if ($matchesInstallation -isnot [bool] -or !$matchesInstallation) { return 'Blocked' }
            $removed = Invoke-QuantumOpsMsi '/x' $env:QOPS_CURRENT
            if ($removed -notin 0,3010) { return 'RemovalFailed' }
            try {
                if ((Invoke-QuantumOpsMsi '/i' $env:QOPS_OLD) -in 0,3010) { return 'Restored' }
            } catch { } # A failed launch also needs recovery.
            if ((Invoke-QuantumOpsMsi '/i' $env:QOPS_CURRENT) -in 0,3010) { return 'Reinstalled' }
            return 'ReinstallFailed'
        } finally { $previous.Dispose() }
    } finally { $current.Dispose() }
}

if ($MyInvocation.InvocationName -ne '.') {
    $result = 'Blocked'
    try {
        $parent = Get-Process -Id ([int]$env:QOPS_PARENT) -ErrorAction SilentlyContinue
        if ($parent -and !$parent.WaitForExit(30000)) { throw 'QuantumOps is still running.' }
        if (Get-Process -Name QuantumOps -ErrorAction SilentlyContinue) { throw 'QuantumOps was relaunched.' }
        $result = Invoke-QuantumOpsRollback
    } catch { $result = 'CheckInstallation' }
    $folder = Split-Path -Parent $env:QOPS_CURRENT
    [IO.File]::WriteAllText((Join-Path $folder 'rollback-result.txt'), $result)
    if ($result -notin 'Restored','Reinstalled') {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show("Rollback did not complete. Check whether BuildFinch or QuantumOps is installed. If needed, run the verified current installer in $folder.",'BuildFinch recovery')
    }
}
