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
        return $Name -match '(^|/)(private|internal|secrets|dist|bin|obj|TestResults)/|(^|/)(\.env(?!\.example$)(\.|$)|upgrade-profile\.json$|legacy-project\.json$)|\.(key|pem|p12|pfx|bundle|msi|msix|pkg|tar\.gz)$'
    }
    $tracked = @(git ls-files)
    Confirm-ReleaseCheck ($tracked.Count -gt 0 -and !($tracked | Where-Object {Test-PrivatePath $_})) 'exclude private files and historical packages'
    foreach ($sample in '.env','.env.local','internal/notes.md','private/backup.bundle','upgrade-profile.json','dist/old.msi','QuantumOps.msix') {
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
        'tests/DomainSmoke/DomainSmoke.csproj'
        'tests/QuantumOps.Tests/QuantumOps.Tests.csproj'
        'tests/Transfer/Transfer.csproj'
        'tests/TraySmoke/TraySmoke.csproj'
    )
    Confirm-ReleaseCheck (!(Compare-Object $expectedProjects $projects)) 'standalone desktop solution and test projects'
    $pin = [Convert]::FromBase64String((Get-Content -Raw src/QuantumOps/Updates/update-public-key.txt).Trim())
    $verifier = [Security.Cryptography.ECDsa]::Create()
    try {
        $consumed = 0
        $verifier.ImportSubjectPublicKeyInfo($pin, [ref]$consumed)
        Confirm-ReleaseCheck ($consumed -eq $pin.Length -and $verifier.KeySize -eq 256 -and
            (Get-Content src/QuantumOps/QuantumOps.csproj -Raw).Contains('LogicalName="UpdatePublicKey"')) 'embedded update verification key'
    } finally { $verifier.Dispose() }
    $client = Get-Content -Raw src/QuantumOps/Expo/ExpoClient.cs
    Confirm-ReleaseCheck ($client -notmatch '(?i)[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}' -and $client -notmatch 'const string ProjectId') 'no embedded Expo project'
    $fixtures = Get-Content -Raw tests/QuantumOps.Tests/ExpoSessionTests.cs
    Confirm-ReleaseCheck ($fixtures.Contains('11111111-2222-4333-8444-555555555555') -and $fixtures.Contains('sample-mobile')) 'fictional Expo fixtures'
    foreach ($file in 'src/QuantumOps/LoginStartup.cs','src/QuantumOps/CredentialStore.cs','src/QuantumOps/WindowsTrayHost.cs','packaging/Info.plist','packaging/Signing.ps1','packaging/build.ps1') {
        if (!(Get-Content $file -Raw).Contains('org.quantumops.desktop')) { throw "Unexpected identifier in $file" }
    }
    $license = (Get-Content LICENSE -Raw) -replace '\s+', ' '
    Confirm-ReleaseCheck ($license.StartsWith('MIT License Copyright (c) 2026 QuantumOps copyright holders') -and
        $license.Contains('Permission is hereby granted, free of charge') -and
        $license.Contains('The above copyright notice and this permission notice shall be included in all copies or substantial portions') -and
        $license.Contains('THE SOFTWARE IS PROVIDED "AS IS"') -and
        ([xml](Get-Content src/QuantumOps/QuantumOps.csproj -Raw)).Project.PropertyGroup.PackageLicenseExpression -eq 'MIT' -and
        (Get-Content CONTRIBUTING.md -Raw).Contains('[MIT License](LICENSE)')) 'MIT license, attribution and contribution policy'
    Confirm-ReleaseCheck ((Get-Content packaging/README.md -Raw) -notmatch '## Internal update distribution' -and (Get-Content README.md -Raw).Contains('[MIT License](LICENSE)')) 'separate private operator notes from user documentation'
    $workflow = Get-Content -Raw .github/workflows/secret-scan.yml
    foreach ($expected in '  push:', '  pull_request:', 'contents: read', 'fetch-depth: 0', 'persist-credentials: false', 'sha256sum -c', 'gitleaks" git --redact=100', '--log-opts=--all') {
        if (!$workflow.Contains($expected)) { throw "Missing secret scanning requirement $expected" }
    }
    Confirm-ReleaseCheck ($workflow -match 'actions/checkout@[a-f0-9]{40}' -and $workflow -notmatch 'pull_request_target') 'pinned redacted secret scan on pushes and pull requests'
    if ($CleanBaseline) {
        Confirm-ReleaseCheck ((git rev-list --all --count) -eq 1 -and !(git tag --list)) 'single sanitized baseline with no historical tags'
    }
} finally { Pop-Location }
