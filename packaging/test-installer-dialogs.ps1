# Query the compiled MSI without starting an installation or changing machine state.
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $installer.OpenDatabase((Resolve-Path -LiteralPath $Path).Path, 0)

function Assert-MsiRow([string]$Table, [hashtable]$Fields) {
    $condition = ($Fields.Keys | ForEach-Object { "``$_`` = '$($Fields[$_])'" }) -join ' AND '
    $view = $database.OpenView("SELECT * FROM ``$Table`` WHERE $condition")
    try {
        $view.Execute()
        if (!$view.Fetch()) { throw "Missing MSI $Table record for $condition" }
    } finally { $view.Close() }
}

# An unset ErrorDialog can leave the dialog name blank in an error 2803 log.
Assert-MsiRow Property @{ Property = 'ErrorDialog'; Value = 'ErrorDlg' }
$view = $database.OpenView('SELECT `Attributes`, `Control_First` FROM `Dialog` WHERE `Dialog` = ''ErrorDlg''')
try {
    $view.Execute()
    $row = $view.Fetch()
    $msidbDialogAttributesError = 0x10000
    if (!$row -or !($row.IntegerData(1) -band $msidbDialogAttributesError) -or $row.StringData(2) -cne 'ErrorText') {
        throw 'ErrorDlg must have the MSI error style and start with ErrorText.'
    }
} finally { $view.Close() }
Assert-MsiRow Control @{ Dialog_ = 'ErrorDlg'; Control = 'ErrorText'; Type = 'Text' }
foreach ($response in 'Abort','Cancel','Ignore','No','Ok','Retry','Yes') {
    Assert-MsiRow ControlEvent @{ Dialog_ = 'ErrorDlg'; Event = 'EndDialog'; Argument = "Error$response" }
}

# Windows selects the classic or Restart Manager prompt at runtime.
foreach ($dialog in 'FilesInUse','MsiRMFilesInUse') {
    Assert-MsiRow Dialog @{ Dialog = $dialog }
    Assert-MsiRow Control @{ Dialog_ = $dialog; Type = 'ListBox'; Property = 'FileInUseProcess' }
    Assert-MsiRow ControlEvent @{ Dialog_ = $dialog; Event = 'EndDialog'; Argument = 'Exit' }
}
Assert-MsiRow ControlEvent @{ Dialog_ = 'FilesInUse'; Event = 'EndDialog'; Argument = 'Retry' }
Assert-MsiRow ControlEvent @{ Dialog_ = 'MsiRMFilesInUse'; Event = 'RMShutdownAndRestart' }
Assert-MsiRow Binary @{ Name = 'WixUI_Ico_Info' }
Assert-MsiRow Binary @{ Name = 'WixUI_Bmp_Banner' }
Assert-MsiRow TextStyle @{ TextStyle = 'WixUI_Font_Title' }
Write-Output 'Verified MSI error, files-in-use and Restart Manager dialogs.'
