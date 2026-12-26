# Read-only distribution checks. Run from a checkout with the proposed changes staged.
param([switch]$CleanBaseline)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location (Split-Path $PSScriptRoot)
try {
    function Confirm-ReleaseCheck([bool]$Passed, [string]$Description) {
        if (!$Passed) { throw "Release check failed - $Description" }
        Write-Output "Passed $Description"
    }
    function Test-PrivatePath([string]$Name) {
        return $Name -match '(^|/)(private|internal|secrets|dist|bin|obj|TestResults)/|(^|/)(\.env(?!\.example$)(\.|$)|upgrade-profile\.json$|legacy-project\.json$)|\.(key|pem|p12|pfx|bundle|msi|pkg|tar\.gz)$'
    }
    $tracked = @(git ls-files)
    Confirm-ReleaseCheck ($tracked.Count -gt 0 -and !($tracked | Where-Object {Test-PrivatePath $_})) 'exclude private files and historical packages'
    foreach ($sample in '.env','.env.local','internal/notes.md','private/backup.bundle','upgrade-profile.json','dist/old.msi') {
        if (!(Test-PrivatePath $sample)) { throw 'Sensitive path rule regression' }
        git check-ignore --no-index --quiet -- $sample
    }
    $solution = [xml](Get-Content QuantumOps.slnx -Raw)
    $projects = @($solution.SelectNodes('//Project') | ForEach-Object { $_.Path })
    foreach ($project in $projects) {
        if (!(Test-Path -LiteralPath $project) -or (Get-Content $project -Raw) -match 'Microsoft.AspNetCore|Microsoft.NET.Sdk.Web') {
            throw "Unexpected project or server dependency in $project"
        }
    }
    $expectedProjects = @(
        'src/QuantumOps/QuantumOps.csproj'
        'tests/QuantumOps.Tests/QuantumOps.Tests.csproj'
        'tests/Transfer/Transfer.csproj'
        'tests/TraySmoke/TraySmoke.csproj'
    )
    Confirm-ReleaseCheck (!(Compare-Object $expectedProjects $projects)) 'standalone desktop solution and test projects'
    $client = Get-Content -Raw src/QuantumOps/Expo/ExpoClient.cs
    Confirm-ReleaseCheck ($client -notmatch '(?i)[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}' -and $client -notmatch 'const string ProjectId') 'no embedded Expo project'
    $fixtures = Get-Content -Raw tests/QuantumOps.Tests/ExpoSessionTests.cs
    Confirm-ReleaseCheck ($fixtures.Contains('11111111-2222-4333-8444-555555555555') -and $fixtures.Contains('sample-mobile')) 'fictional Expo fixtures'
    foreach ($file in 'src/QuantumOps/LoginStartup.cs','src/QuantumOps/CredentialStore.cs','src/QuantumOps/WindowsTrayHost.cs','packaging/Info.plist','packaging/Signing.ps1','packaging/build.ps1') {
        if (!(Get-Content $file -Raw).Contains('org.quantumops.desktop')) { throw "Unexpected identifier in $file" }
    }
    Confirm-ReleaseCheck ((Get-Content LICENSE -Raw) -match 'All rights reserved' -and (Get-Content CONTRIBUTING.md -Raw) -match 'authorized collaborators') 'proprietary license and contribution policy'
    Confirm-ReleaseCheck ((Get-Content packaging/README.md -Raw) -notmatch '## Internal update distribution' -and (Get-Content README.md -Raw).Contains('[LICENSE](LICENSE)')) 'separate private operator notes from user documentation'
    $workflow = Get-Content -Raw .github/workflows/secret-scan.yml
    foreach ($expected in '  push:', '  pull_request:', 'contents: read', 'fetch-depth: 0', 'persist-credentials: false', 'sha256sum -c', 'gitleaks" git --redact=100', '--log-opts=--all') {
        if (!$workflow.Contains($expected)) { throw "Missing secret scanning requirement $expected" }
    }
    Confirm-ReleaseCheck ($workflow -match 'actions/checkout@[a-f0-9]{40}' -and $workflow -notmatch 'pull_request_target') 'pinned redacted secret scan on pushes and pull requests'
    if ($CleanBaseline) {
        Confirm-ReleaseCheck ((git rev-list --all --count) -eq 1 -and !(git tag --list)) 'single sanitized baseline with no historical tags'
    }
} finally { Pop-Location }
