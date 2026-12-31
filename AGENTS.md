# BuildFinch maintainer guide

## Project map

BuildFinch is a standalone C# and Avalonia desktop app for Windows, macOS and
Linux. Open `BuildFinch.slnx` from the repository root. Use the installed .NET
SDK. The app connects directly to Expo and needs no Docker service.

- `src/BuildFinch/` contains the app. Start with `Program.cs`, `MainWindow.cs`
  and the feature-specific files. `Expo/` contains the GraphQL queries, client,
  permissions and costs. Tests reference the same application assembly.
- `tests/BuildFinch.Tests/` contains xUnit and headless UI tests. `tests/Transfer/`
  checks HTTP transfers on loopback. `tests/TraySmoke/` uses a temporary Windows
  tray icon. See [testing](docs/TESTING.md) for coverage and optional live tests.
- `packaging/` contains build, signing and verification scripts. Generated tools
  and staging files live in `packaging/bin/`. Keep release output in `dist/`.
- See [README](README.md) for user behavior, [roadmap](docs/ROADMAP.md) for plans
  and [contributing](CONTRIBUTING.md) for the normal branch and review process.
- `pages/` contains the GitHub Pages site. Run `node --test tests/site.test.mjs`
  for website changes. Keep project documentation in `docs/`.

## Privacy and user data

The [GitHub repository](https://github.com/michealmueller/BuildFinch) and all release files are public. BuildFinch uses the [MIT License](LICENSE) for distributions. Preserve the copyright and permission notices in every distribution.
Review every diff for public exposure. Keep real tokens,
project IDs, private upgrade profiles, signing keys and installers out of Git.
Use fictional fixtures. Leave any ignored `.env` alone. The app uses the OS
credential store or a session-only token. Keep Expo authorization headers off
archive downloads, update requests, logs, QR codes and clipboard links.

Use BuildFinch for the assembly, executable, installation paths, app identity and signed manifest product. Releases before 3.10.2 use an incompatible identity and cannot be rollback targets. Preserve the new Windows upgrade code and portable executable path.
Moving a portable installation can break startup and tray registration. Check
for an existing instance in the tray before testing a new binary. A second
launch can simply restore the older running version.

## Build and test

Run from the root in PowerShell 7.3+ on Windows for release checks.
Use .NET 10. If the machine has only .NET 11, set
`$env:DOTNET_ROLL_FORWARD = 'Major'` for this shell. If no NuGet source is
configured, add `-p:RestoreSources=https://api.nuget.org/v3/index.json` to build.

Run [focused local tests](docs/TESTING.md#focused-local-checks) for the changed
behavior. For a version bump, run `./packaging/test-version.ps1` once. It checks
update detection, About, navigation and the website. Use `-AdditionalFilter` to
include other affected desktop tests in the same run. Reuse passing results
for unchanged code. Run relevant packaging simulations for packaging changes
and `dotnet run --project tests/TraySmoke` in an interactive Windows session
for tray changes.

GitHub Actions runs the full desktop, loopback transfer and packaging suites
on protected main. Reserve the full local suite and coverage for investigation
or an explicit request. Keep the release checks below.

Launch manually with `dotnet run --project src/BuildFinch`. Automated tests
need no Expo credentials. The live transfer test requires explicit opt-in and
an independent checksum. The signing tests use simulations.

## Branch rules

Begin work on a feature branch. Direct pushes to `main`, force pushes and deletion
are blocked. Open a PR and request code-owner review from @michealmueller.
New code changes dismiss stale approvals. Only the owner has an exception at PR
merge time, so they can merge their own PRs. Do not exercise that exception or
change protections without explicit permission. Never run untrusted PR code in
the Windows release account.

## Prepare a release

1. Check `git status -sb`, the origin URL, GitHub visibility, current releases
   and `git ls-remote --heads --tags origin`. The public repository is
   `michealmueller/BuildFinch`. Use a new numeric `X.Y.Z` tag without a leading `v`.
   Do not move a published tag or overwrite earlier packages.
2. Set `Version` and pin `PreviousRelease` to the previous signed stable release
   in `src/BuildFinch/BuildFinch.csproj`. Rollback requires a compatible release
   from 3.10.2 onward.
   Update README filenames,
   the About notes in `SettingsView.cs`, update fixtures in `ManagementTests.cs`
   and any affected navigation tests. Check the previous version in the
   [packaging guide](packaging/README.md). Run the focused checks above.
3. Stage only intended paths. Review `git diff --cached`, run
   `git diff --cached --check`, `git check-ignore .env` and
   `./packaging/test-readiness.ps1`. Readiness checks the Git index.
4. Commit and push when authorized. After committing, run
   `gitleaks git --redact=100 --log-opts=--all .` once before pushing.
   Use the reviewed commit on `main` for releases. Confirm the remote SHA
   and GitHub **Secret scan** result. Build from a clean checkout.
   Record the release SHA before packaging.

## Package and verify

The [Build installers workflow](.github/workflows/installers.yml) runs on pushes
to protected main. Keep PR checks and build steps free of signing credentials.
Never run unreviewed code in the update-signing environment. Review workflow,
packaging and key changes carefully. Keep action references pinned to full SHAs.

- Ordinary merges produce a seven-day Actions artifact with four packages,
  checksums and an unsigned manifest. Do not publish this artifact as an update.
- Desktop tests, standalone packaging, Store packaging and the Linux/SBOM workflow run in parallel.
  All four must pass before signing. The draft also requires both detached
  signatures and the Secret scan for the same main commit.
- The Store job builds and validates a separate x64 MSIX from the same commit.
  Keep the three public Store identity values in repository variables. Version
  bumps require the Store job before drafting. Attach its exact unsigned MSIX
  as the thirteenth release asset for manual Partner Center upload. The draft job
  verifies its SHA-256 against the Store job. Keep it outside the twelve other release files.
  The signed checksums cover six packages, the AppImage .zsync file and the SBOM. The update manifest covers only MSI, both PKGs and tar.gz. The Actions copy expires after 30 days.
  Never resubmit an unchanged version from an ordinary validation build.
- Version bumps automatically sign the manifest and checksum list and create a draft.
  Set PreviousRelease to the latest published stable version. Do not rebuild
  packages, sign locally or create a second tag. Publish the pending draft
  before merging another version bump.

## Publish on GitHub

Wait for both Secret scan and Build installers to pass for the release commit.
Verify the annotated tag points to the reviewed SHA and all thirteen draft assets
passed the digest checks. Review generated release notes, platform requirements
and OS signing status. Never publish a partial draft. Rerun a failed draft job
against its original artifacts. Do not move existing tags or replace files.

Only with explicit release approval, publish the verified draft as latest stable.
Confirm the public latest endpoint, thirteen expected assets and update detection.
Rely on the successful draft job for digest checks. Only download packages for
independent verification when requested or investigating a discrepancy.
Leave installation to the user unless separately requested.
Report actual OS installation tests separately from structural checks.

## Keep the Flatpak candidate current

After every stable release is published, compare the latest GitHub release with
[`packaging/flathub/io.github.michealmueller.BuildFinch.yml`](packaging/flathub/io.github.michealmueller.BuildFinch.yml).
Check the tag, the commit it points to, and the version and UTC publication
date used for MetaInfo. Verify that the desktop entry, square icon and MetaInfo
come from the tagged `packaging/` directory. Never guess a future release SHA.

If the manifest is stale, report the differences to the maintainer for a manual
update under [Flathub's AI policy](https://docs.flathub.org/docs/for-app-authors/requirements#generative-ai-policy).
Recheck `nuget-sources.json` when dependencies or the SDK change. Keep
`flathub.json` limited to x86_64 unless architecture support is expanded.

Use a follow-up BuildFinch PR from current `main` for the maintainer's changes.
No app version bump is needed for a manifest-only sync. Verify the
[Flatpak candidate workflow](.github/workflows/flatpak-candidate.yml) passes
manifest lint, the default Ubuntu build and repository lint for the new pin.
Report any pending update or failed check in the release handoff. Keep the
Flathub submission separate from this repository maintenance.
