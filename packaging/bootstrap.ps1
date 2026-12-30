# Install packaging tools in the ignored local build directory.
param([ValidateSet('all','win-x64','osx-arm64','osx-x64','linux-x64','verify')][string]$Target = 'all')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:DOTNET_ROOT="$env:ProgramFiles\dotnet"
$env:Path="$env:DOTNET_ROOT;$env:Path"
$tools = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot 'bin')).FullName
if ($Target -in 'all','win-x64','verify' -and !(Test-Path "$tools/wix.exe")) {
    dotnet tool install wix --version 5.0.2 --tool-path $tools --add-source https://api.nuget.org/v3/index.json
}
function Install-ArchiveTool([string]$name, [string]$url, [string]$sha256) {
    $archive = Join-Path $tools "$name.zip"
    Invoke-WebRequest $url -OutFile $archive
    if ((Get-FileHash $archive).Hash -ne $sha256) { throw "Unexpected $name archive digest." }
    Expand-Archive $archive -DestinationPath (Join-Path $tools $name) -Force
}
if ($Target -in 'all','win-x64') {
    Install-ArchiveTool ui-5.0.2 'https://api.nuget.org/v3-flatcontainer/wixtoolset.ui.wixext/5.0.2/wixtoolset.ui.wixext.5.0.2.nupkg' '5ef2c707614b9f70b6bbadd2d4abcb4124efee215e9b16bfbc80113079a604c7'
}
if ($Target -in 'all','verify' -or $Target -like 'osx-*') {
    Install-ArchiveTool mac 'https://github.com/deploymenttheory/go-macos-pkg/releases/download/v0.8.0/macospkg_0.8.0_windows_amd64.zip' 'fff977398b7c43f9e692ac19423fc1288af3aeb783e104ec6ce5fa6b3cb33460'
}
if ($Target -eq 'all' -or $Target -like 'osx-*') {
    Install-ArchiveTool sign 'https://github.com/indygreg/apple-platform-rs/releases/download/apple-codesign/0.29.0/apple-codesign-0.29.0-x86_64-pc-windows-msvc.zip' '54bb500e2da7a8de02fcae0f331d1cac6e6d7173b4281042ff9c528ba3159aaa'
}
