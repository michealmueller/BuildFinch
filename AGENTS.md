# QuantumOps maintainer guide

## Project map

QuantumOps is a standalone C# and Avalonia desktop app for Windows, macOS and
Linux. Open `QuantumOps.slnx` from the repository root. Use the installed .NET
SDK. The app connects directly to Expo and needs no Docker service.

- `src/QuantumOps/` contains the app. Start with `Program.cs`, `MainWindow.cs`
  and the feature-specific files. `Expo/` contains the GraphQL queries, client,
  permissions and costs. Tests reference the same application assembly.
- `tests/QuantumOps.Tests/` contains xUnit and headless UI tests. `tests/Transfer/`
  checks HTTP transfers on loopback. `tests/TraySmoke/` uses a temporary Windows
  tray icon. See [testing](docs/TESTING.md) for coverage and optional live tests.
- `packaging/` contains build, signing and verification scripts. Generated tools
  and staging files live in `packaging/bin/`. Keep release output in `dist/`.
- See [README](README.md) for user behavior, [roadmap](docs/ROADMAP.md) for plans
  and [contributing](CONTRIBUTING.md) for the normal branch and review process.

## Privacy and user data

The repository is private. QuantumOps uses the [MIT License](LICENSE) starting
with 3.3.2. Preserve the copyright and permission notices in every distribution.
Keep the repository private unless the maintainer requests a change. Keep real tokens,
project IDs, private upgrade profiles, signing keys and installers out of Git.
Use fictional fixtures. Leave any ignored `.env` alone. The app uses the OS
credential store or a session-only token. Keep Expo authorization headers off
archive downloads, update requests, logs, QR codes and clipboard links.

Preserve the app identifier, Windows upgrade code and portable executable path.
Moving a portable installation can break startup and tray registration. Check
for an existing instance in the tray before testing a new binary. A second
launch can simply restore the older running version.

## Build and test

Run from the root in PowerShell 7.3+ on Windows for the full release workflow.
Use .NET 10. If the machine has only .NET 11, set
`$env:DOTNET_ROLL_FORWARD = 'Major'` for this shell. If no NuGet source is
configured, add `-p:RestoreSources=https://api.nuget.org/v3/index.json` to build.

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
dotnet build QuantumOps.slnx
dotnet test QuantumOps.slnx --no-build --collect:"XPlat Code Coverage"
dotnet run --no-build --project tests/Transfer
dotnet run --no-build --project tests/TraySmoke  # Interactive Windows session
./packaging/test-signing.ps1
sh packaging/test-postinstall.sh  # Git for Windows provides sh
```

Launch manually with `dotnet run --project src/QuantumOps`. Automated tests
need no Expo credentials. The live transfer test requires explicit opt-in and
an independent checksum. The signing tests use simulations.

## Prepare a release

1. Check `git status -sb`, the origin URL, GitHub visibility, current releases
   and `git ls-remote --heads --tags origin`. The private repository is
   `michealmueller/qops`. Use a new numeric `X.Y.Z` tag without a leading `v`.
   Do not move a published tag or overwrite earlier packages.
2. Set `Version` in `src/QuantumOps/QuantumOps.csproj`. Update README filenames,
   the About notes in `SettingsView.cs`, update fixtures in `ManagementTests.cs`
   and any affected navigation tests. Check the previous version in the
   [packaging guide](packaging/README.md). Run the build and tests above.
3. Stage only intended paths. Review `git diff --cached`, run
   `git diff --cached --check`, `git check-ignore .env` and
   `./packaging/test-readiness.ps1`. Readiness checks the Git index.
   Run `gitleaks git --redact=100 --log-opts=--all .` with Gitleaks installed.
4. Commit and push when authorized. Use the reviewed commit on `main` for
   releases. Confirm the remote SHA and GitHub **Secret scan** result. Build
   from a clean checkout. Record the release SHA before packaging.

## Package and verify

Run `./packaging/bootstrap.ps1` on a new Windows build host. For upgrades,
place the previous release files in `dist/<previous version>/` and verify their
SHA-256 digests against GitHub. The example uses the 3.3.1 to 3.3.2 upgrade.
Change `$previous` for the next release. Use a fresh staging directory so that
only the six new files reach the release folder.

```powershell
$releaseSha = git rev-parse HEAD
if (git status --porcelain) { throw "Use a clean checkout for release builds" }
$previous = '3.3.1'
$version = ([xml](Get-Content src/QuantumOps/QuantumOps.csproj -Raw)).Project.PropertyGroup.Version
$out = "dist/$version"
if (Test-Path -LiteralPath $out) { throw "Release folder already exists" }
$stage = (New-Item -ItemType Directory -Path "packaging/bin/release-$([guid]::NewGuid())").FullName
Copy-Item -Path "dist/$previous/QuantumOps-$previous-*" -Destination $stage
./packaging/build.ps1 -OutputDirectory $stage
./packaging/verify.ps1 -OutputDirectory $stage -UpgradeFrom $previous
if ((git rev-parse HEAD) -ne $releaseSha -or (git status --porcelain)) { throw "Source changed during packaging" }
New-Item -ItemType Directory -Path $out | Out-Null
Copy-Item -Path "$stage/QuantumOps-$version-*","$stage/SHA256SUMS.txt","$stage/updates.json" -Destination $out
Get-FileHash -Path "$out/*" -Algorithm SHA256
```

Verification checks package contents, architectures and upgrade metadata.
Report native installation, live Expo and upgrade trials separately. Default
builds have an unsigned Windows MSI, ad hoc signed Mac apps and unsigned,
unnotarized PKGs. Disclose this in the release notes. Follow the packaging
guide for production signing and notarization.

## Publish on GitHub

1. On release authorization, run `git tag -a $version $releaseSha -m "QuantumOps $version"`
   with the recorded SHA, then `git push origin "refs/tags/$version"`. Verify
   the peeled tag points to the build commit using
   `git ls-remote origin "refs/tags/$version*"`.
2. Create a draft named `QuantumOps X.Y.Z` for that tag. Include changes,
   platform requirements, upgrade instructions and signing status. Use GitHub
   Releases or the authenticated GitHub REST API. This workstation uses Git
   Credential Manager. Keep authorization in memory and use it only with
   GitHub's API and upload hosts. Never print credentials or store them in scripts.
3. Upload the Windows x64 MSI, macOS arm64 and x64 PKGs, Linux x64 tar.gz,
   `SHA256SUMS.txt` and `updates.json`. For the API, create the draft via
   `POST /repos/{owner}/{repo}/releases`, then send each file as binary to
   the returned upload URL with its filename. Resume an interrupted draft by
   checking existing asset digests before uploading missing files.
4. Compare all six GitHub asset names, sizes and SHA-256 digests against local
   files. Publish the verified draft as the latest stable release. Recheck
   the release URL, tag, assets, repository privacy and clean Git status.
5. A private GitHub release requires GitHub access. For users without accounts,
   distribute the verified packages manually or use a trusted internal share.
   For app updates, copy the packages first and `updates.json` last. The desktop
   updater expects a directory with direct file access.
