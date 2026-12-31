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
    foreach ($sample in '.env','.env.local','internal/notes.md','private/backup.bundle','upgrade-profile.json','dist/old.msi','BuildFinch.msix') {
        if (!(Test-PrivatePath $sample)) { throw 'Sensitive path rule regression' }
        git check-ignore --no-index --quiet -- $sample
    }
    $solution = [xml](Get-Content BuildFinch.slnx -Raw)
    $projects = @($solution.SelectNodes('//Project') | ForEach-Object { $_.Path })
    foreach ($project in $projects) {
        if (!(Test-Path -LiteralPath $project) -or (Get-Content $project -Raw) -match 'Microsoft.AspNetCore|Microsoft.NET.Sdk.Web') {
            throw "Unexpected project or server dependency in $project"
        }
    }
    $expectedProjects = @(
        'src/BuildFinch/BuildFinch.csproj'
        'tests/DomainSmoke/DomainSmoke.csproj'
        'tests/BuildFinch.Tests/BuildFinch.Tests.csproj'
        'tests/Transfer/Transfer.csproj'
        'tests/TraySmoke/TraySmoke.csproj'
    )
    Confirm-ReleaseCheck (!(Compare-Object $expectedProjects $projects)) 'standalone desktop solution and test projects'
    $pin = [Convert]::FromBase64String((Get-Content -Raw src/BuildFinch/Updates/update-public-key.txt).Trim())
    $verifier = [Security.Cryptography.ECDsa]::Create()
    try {
        $consumed = 0
        $verifier.ImportSubjectPublicKeyInfo($pin, [ref]$consumed)
        Confirm-ReleaseCheck ($consumed -eq $pin.Length -and $verifier.KeySize -eq 256 -and
            (Get-Content src/BuildFinch/BuildFinch.csproj -Raw).Contains('LogicalName="UpdatePublicKey"')) 'embedded update verification key'
    } finally { $verifier.Dispose() }
    $client = Get-Content -Raw src/BuildFinch/Expo/ExpoClient.cs
    Confirm-ReleaseCheck ($client -notmatch '(?i)[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}' -and $client -notmatch 'const string ProjectId') 'no embedded Expo project'
    $fixtures = Get-Content -Raw tests/BuildFinch.Tests/ExpoSessionTests.cs
    Confirm-ReleaseCheck ($fixtures.Contains('11111111-2222-4333-8444-555555555555') -and $fixtures.Contains('sample-mobile')) 'fictional Expo fixtures'
    foreach ($file in 'src/BuildFinch/LoginStartup.cs','src/BuildFinch/CredentialStore.cs','src/BuildFinch/WindowsTrayHost.cs','packaging/Info.plist','packaging/Signing.ps1','packaging/build.ps1') {
        if (!(Get-Content $file -Raw).Contains('org.buildfinch.desktop')) { throw "Unexpected identifier in $file" }
    }
    $license = (Get-Content LICENSE -Raw) -replace '\s+', ' '
    Confirm-ReleaseCheck ($license.StartsWith('MIT License Copyright (c) 2026 BuildFinch copyright holders') -and
        $license.Contains('Permission is hereby granted, free of charge') -and
        $license.Contains('The above copyright notice and this permission notice shall be included in all copies or substantial portions') -and
        $license.Contains('THE SOFTWARE IS PROVIDED "AS IS"') -and
        ([xml](Get-Content src/BuildFinch/BuildFinch.csproj -Raw)).Project.PropertyGroup.PackageLicenseExpression -eq 'MIT' -and
        (Get-Content CONTRIBUTING.md -Raw).Contains('[MIT License](LICENSE)')) 'MIT license, attribution and contribution policy'
    Confirm-ReleaseCheck ((Get-Content packaging/README.md -Raw) -notmatch '## Internal update distribution' -and (Get-Content README.md -Raw).Contains('[MIT License](LICENSE)')) 'separate private operator notes from user documentation'
    $workflow = Get-Content -Raw .github/workflows/secret-scan.yml
    foreach ($expected in '  push:', '  pull_request:', 'contents: read', 'fetch-depth: 0', 'persist-credentials: false', 'sha256sum -c', 'gitleaks" git --redact=100', '--log-opts=--all') {
        if (!$workflow.Contains($expected)) { throw "Missing secret scanning requirement $expected" }
    }
    Confirm-ReleaseCheck ($workflow -match 'actions/checkout@[a-f0-9]{40}' -and $workflow -notmatch 'pull_request_target') 'pinned redacted secret scan on pushes and pull requests'
    # Check the release dependencies on PRs, before the main-only workflow can run.
    $workflow = Get-Content -Raw .github/workflows/installers.yml
    $jobs = @{}
    foreach ($job in [regex]::Matches($workflow, '(?ms)^  ([\w-]+):\r?\n(.*?)(?=^  \S|\z)')) {
        $jobs[$job.Groups[1].Value] = $job.Groups[2].Value
    }
    foreach ($name in 'tests','installers','store','portable') {
        Confirm-ReleaseCheck ($jobs[$name] -and
            $jobs[$name] -notmatch '(?m)^    needs:|needs\.|UPDATE_SIGNING_KEY|contents: write|continue-on-error: true') "independent $name job without signing or release permissions"
    }
    foreach ($name in 'installers','store') {
        Confirm-ReleaseCheck ($jobs[$name].Contains('fetch-depth: 2') -and $jobs[$name].Contains('Get-FirstParentVersion')) "$name compares the first parent"
    }
    foreach ($check in 'dotnet test BuildFinch.slnx','tests/Transfer','test-signing.ps1','test-security.ps1','test-artifact.ps1','test-msix.ps1','test-postinstall.sh') {
        if (!$jobs.tests.Contains($check)) { throw "Missing CI test $check" }
    }
    Confirm-ReleaseCheck ($jobs.tests -notmatch 'secrets\.|dotnet test .*--filter') 'unfiltered test suite without release secrets'
    $sign = $jobs.sign -split '\r?\n'
    $portable = Get-Content -Raw .github/workflows/portable.yml
    Confirm-ReleaseCheck ($jobs.portable.Contains('uses: ./.github/workflows/portable.yml') -and
        $portable.Contains('workflow_call:') -and $portable -notmatch 'secrets\.|contents: write|UPDATE_SIGNING_KEY' -and
        $jobs.sign.Contains('needs.portable.outputs.artifacts') -and $jobs.sign.Contains('needs.portable.outputs.hashes') -and
        $jobs.draft.Contains('needs.sign.outputs.signed')) 'portable builds supply exact artifacts and digests before signing'
    $draft = $jobs.draft -split '\r?\n'
    Confirm-ReleaseCheck ($sign -contains '    needs: [tests, installers, store, portable]' -and
        $sign -contains "    if: success() && (needs.installers.outputs.mode == 'draft' || needs.installers.outputs.mode == 'transition')" -and
        $sign -contains '    environment: update-signing') 'signing waits for tests and all packaging jobs'
    Confirm-ReleaseCheck ($draft -contains '    needs: [tests, installers, store, portable, sign]' -and
        $draft -contains "    if: success() && needs.installers.outputs.mode == 'draft'" -and
        $jobs.draft -notmatch 'UPDATE_SIGNING_KEY') 'draft requires successful signing and a version bump'
    if ($CleanBaseline) {
        Confirm-ReleaseCheck ((git rev-list --all --count) -eq 1 -and !(git tag --list)) 'single sanitized baseline with no historical tags'
    }
} finally { Pop-Location }
