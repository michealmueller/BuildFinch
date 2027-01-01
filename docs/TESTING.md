# Testing BuildFinch

Run locally from the project root with the .NET 10 SDK. With only .NET 11 installed, set `$env:DOTNET_ROLL_FORWARD='Major'` for the PowerShell session to allow the .NET 10 tests to run on runtime 11. If the machine has no package source configured, add `-p:RestoreSources=https://api.nuget.org/v3/index.json` to each command.

## Focused local checks

Choose the checks that cover the change. On a version bump, `./packaging/test-version.ps1` runs the updater, About and navigation cases affected by version edits, then the website tests. It needs PowerShell 7.3+ and Node.js 22.7+. For a diagnostics change, include the affected desktop cases in the same build.

```powershell
./packaging/test-version.ps1 -AdditionalFilter 'FullyQualifiedName~BetterStack|FullyQualifiedName~Diagnostic'
```

| Changed area | Local check |
| --- | --- |
| Desktop feature | Filter by class or method, e.g. `dotnet test tests/BuildFinch.Tests --filter FullyQualifiedName~Toolbox` |
| HTTP transfers | `dotnet run --project tests/Transfer` |
| Tray integration | `dotnet run --project tests/TraySmoke` in an interactive Windows session |
| Website or guides | `node --test tests/site.test.mjs` (included in the version check) |
| Release workflow and artifacts | `./packaging/test-readiness.ps1` and `./packaging/test-artifact.ps1` |
| Signing or update security | `./packaging/test-signing.ps1` or `./packaging/test-security.ps1` as applicable |
| Store MSIX or macOS launch hook | `./packaging/test-msix.ps1` or `sh packaging/test-postinstall.sh` as applicable |

## Full local run

The [installer workflow](../.github/workflows/installers.yml) runs the full desktop, transfer and packaging suites on protected main before signing. Use the commands below when investigating a failure, measuring coverage or rehearsing the full build locally.

```sh
dotnet test BuildFinch.slnx --collect:"XPlat Code Coverage"
dotnet run --project tests/Transfer
```

For a faster local rerun after a successful solution build, use `dotnet test BuildFinch.slnx --no-build --collect:"XPlat Code Coverage"` and `dotnet run --no-build --project tests/Transfer`. Rebuild after changing code.

Both commands work without Expo credentials. The transfer harness uses a temporary loopback listener bound to an OS-assigned port.

Run `dotnet run --project tests/DomainSmoke -c Release` in a desktop session for the native Domain Health check.
On Linux without a display, prefix the command with `xvfb-run -a`. The test opens an isolated Avalonia
window, uses fictional DNS and HTTPS replies, checks inherited mail policy and IP reputation results,
exports redacted JSON to a temporary profile and returns Home. It does not install packages or contact providers.
The [Domain Health smoke workflow](../.github/workflows/domain-smoke.yml) runs it on Windows, macOS and Linux.

- Direct Expo client tests use simulated GraphQL responses and archive streams to cover pagination, access control, public links, file types, credential isolation and download errors.
- Desktop tests cover labels, filenames, file integrity and cleanup. Headless Avalonia tests use the real window with a test clipboard and a simulated save location to exercise filters, refresh, paging, copy, progress and cancellation.
- The separate transfer harness uses an actual loopback HTTP server. Its checks are outside the xUnit coverage report.
- Release 2.1 tests decode the actual PNG with ZXing, exercise details, filters and favorites, and check that older favorites cannot cross project boundaries.

## xUnit v3 migration (SEC-002)

The test project uses xUnit v3 with VSTest so the filters and Coverlet command above still work. Avalonia 11's packaged xUnit adapter depends on xUnit v2. The [test-only adapter](../tests/BuildFinch.Tests/HeadlessXunit.cs) runs `[AvaloniaFact]` and `[AvaloniaTheory]` cases on the Avalonia headless dispatcher. Keep UI tests on those attributes. When upgrading Avalonia, check whether its official adapter supports the selected xUnit version before replacing the local adapter.

On 26 December 2026, both the baseline (`bf77680`) and the migrated Debug build passed the same 465 tests on Windows with SDK 11.0.101 and runtime 11.0.1. Both covered 6,156 of 6,653 lines and 4,011 of 4,948 branches. The migrated Release build also passed all 465 tests. The NuGet deprecation check went from five legacy packages to zero.

After a solution build, repeat the dependency checks from the repository root.

```sh
dotnet package list --project BuildFinch.slnx --no-restore --include-transitive --deprecated
dotnet package list --project BuildFinch.slnx --no-restore --include-transitive --vulnerable
dotnet package list --project tests/BuildFinch.Tests --no-restore --include-transitive
```

Check the output for all four projects, including any feed errors. In the test inventory, confirm that `xunit`, `xunit.assert`, `xunit.core`, `xunit.extensibility.core` and `xunit.extensibility.execution` are absent. Check the exact package names because the v3 packages share the same prefix.

## Release coverage map

Use this map to choose focused tests during development. Run the whole solution for releases. The named suites are files in `tests/BuildFinch.Tests`.

| Area | Automated checks |
| --- | --- |
| Home, tool pins, search, timestamp conversion and keyboard navigation | ToolboxTests, NavigationTests, SettingsTests |
| HTTP and TLS checks, history, alerts, cancellation and background timer | ServiceMonitorTests |
| Expo sign-in, discovery, switching, offline access and permissions | ExpoSessionTests, ProjectSwitchTests, ReadinessTests, PermissionTests, ProductivityWindowTests |
| Builds, comparisons, favorites, links and QR codes | WindowTests, DesktopTests, Release21Tests, Release26Tests, Release27Tests, RenderedQrTests |
| Transfers, queues, verification and recovery | ExpoArchiveTests, DownloadManagerTests, DownloadsWindowTests, tests/Transfer |
| Dashboard, activity, alert rules and background notifications | DashboardWindowTests, ActivityTests, RuleTests, TrayNotificationTests |
| Analytics, usage, cost reporting, budgets and export | AnalyticsTests, AnalyticsWindowTests, CostTests, CostWindowTests |
| App lifecycle, tray, icons, settings backups and diagnostics | BackgroundTests, SingleInstanceTests, IconTests, ManagementTests, tests/TraySmoke |
| Updates, signing, rollback and installers | AutomaticUpdateTests, UpdateSecurityTests, UpdateWindowTests and the packaging checks in AGENTS.md |
| Website and downloads | `node --test tests/site.test.mjs` |

For native trials, use a disposable profile on each target OS. Verify credential storage across restart, login registration and removal, file pickers, desktop alerts and tray or taskbar restoration. Check the platform upgrade scenarios in the [packaging guide](../packaging/README.md). Headless fixtures and simulated installers cannot establish these results. Live Expo downloads require the explicit opt-in described below.

## Diagnostic logging

Run `dotnet test BuildFinch.slnx --filter "FullyQualifiedName~Diagnostic|FullyQualifiedName~BetterStack"`. These tests use fictional credentials and an in-memory HTTP handler. They cover event redaction, retention, cleanup, MSI summaries, search and export, first-run timing, persistent opt-out, navigation, errors and failed batches. Run `./packaging/test-security.ps1` to check rollback logging arguments without starting an installer.

In a disposable profile with a dedicated test source, verify sharing starts on. Choose **Turn off sharing** in the notice within 30 seconds of activating the window. Verify no events arrived and sharing stays off after restarting. Check that a session-only restart uses memory and leaves the saved logs unchanged. In normal mode, re-enable sharing and use **Send test event**. Confirm the sample arrives in Live tail, then open About and check for `AboutOpened`. Uncheck sharing in Settings and verify subsequent activity produces local events only. Builds without a source should show sharing as unavailable.

## Service Monitor

Run `dotnet test tests/BuildFinch.Tests --filter FullyQualifiedName~ServiceMonitor`. Headless tests exercise the group and status filters, search, single checks, paused rows and settings validation at the minimum window width. A loopback server accepts a request without responding to verify the configured timeout.

Regression tests load a profile without custom thresholds, preserve historical latency classifications and change thresholds during a request. Simulated failures cover transient errors, threshold crossing across restarts, recovery after the 60-reading history rolls over and independent certificate warnings.

## System navigation

NavigationTests checks that System stays docked across Home, local tools and Expo, and that opening System pages does not start Expo refresh. UpdateWindowTests and UpdateSecurityTests exercise the Updates page and Store behavior before Expo sign-in.

## Service Monitor network checks

Run `dotnet test tests/BuildFinch.Tests --filter FullyQualifiedName~ServiceMonitor`. Loopback tests verify anonymous GET requests, redirects, response headers and rejection of an untrusted TLS certificate. Simulated checks cover saved history, outage and recovery alerts, certificate warnings, cancellation and startup without Expo. No public endpoint is contacted.

The queue test pauses a waiting service as a check slot opens and verifies that only the next active service starts. Rename tests cover validation, cancellation, persistence, paused services and checks that finish during an edit.

## Pipeline

Run `./packaging/test-artifact.ps1` for the version, parallel build, transition, signing and draft tests. Four mock builders wait for each other to prove that they overlap. With OpenSSL on PATH, the simulation also verifies the detached checksum signature using a temporary public key. Run `./packaging/test-security.ps1` to check rejection of missing and mismatched signatures. The tests accept native progress on stderr and check that a failed builder blocks artifact assembly. The remaining checks use an ephemeral key, sample packages and a simulated GitHub API. Check that changing the manifest, replacing a package, failing the secret scan or selecting the wrong key stops release preparation. The .NET suite checks both embedded keys across the transition boundary. See the [release procedure](../packaging/README.md#signed-github-updates) before testing a real artifact.

## Security and recovery

Run `dotnet test BuildFinch.slnx --filter FullyQualifiedName~AutomaticUpdate` and `./packaging/test-security.ps1`. The app fixtures exercise publisher policy, invalid pins, replacement after verification, notification deduplication, local history, diagnostics and rollback. PowerShell tests use an ephemeral test key, fake installer operations and a synthetic draft. They exercise tampering and cancellation without touching an installed app. Set `BUILDFINCH_TEST_RELEASE` to the absolute directory of the current signed assets to check the real host installer signature alongside the signed manifest.

In disposable OS test environments, compare the installed app with Settings diagnostics. Try rollback with an unavailable package and then with both versions published. Confirm the older version opens once, preferences survive, and automatic checks skip the version just left. On Windows, cancel the older installer after uninstall and verify the fallback reinstalls the current version. Check strict mode with unsigned and publisher-signed packages separately.

## Update checks

The Signature tests render the Updates card in light and dark mode, check the brand colors, action placement and progress, and exercise release notes, version skipping, rejected downloads and restart recovery. Package verification checks the compiled MSI artwork, progress subscription, cancel paths and UI conditions, and both macOS welcome resources and architecture restrictions. Verify the native appearance and installer prompts on each OS before distribution.

For Windows error 2803, run `./packaging/test-installer-dialogs.ps1 -Path dist/BuildFinch-3.10.14-win-x64.msi`. Package verification also runs this check. It reads the compiled MSI tables without installing anything. The published 3.10.6 MSI should fail the check because it lacks the ErrorDialog property.

In a disposable Windows VM, upgrade from 3.10.13 with full installer UI and verbose logging (`msiexec /i BuildFinch-3.10.14-win-x64.msi /norestart /L*V upgrade.log`). Test once with BuildFinch closed and again from the same VM snapshot with BuildFinch running. When prompted, confirm the list identifies the running app. Test cancellation and confirm 3.10.13 still opens. Repeat the upgrade, close the app when requested and verify 3.10.14 launches once. Check for error 2803 in both the log and Windows Application events, even if the upgrade succeeded.

Run `dotnet test BuildFinch.slnx --filter FullyQualifiedName~AutomaticUpdate` for the updater tests. Offline fixtures generate temporary keys and exercise release targeting, signatures, redirects, invalid files, retry and cancellation, schedule and backup settings, reminders, diagnostics, native installer arguments, Linux rollback and headless Updates interactions. No real installers run.

- To include an anonymous live metadata check, set `BUILDFINCH_TEST_PUBLIC_UPDATES=1` on the test process.
- To verify a local release with the embedded key, set `BUILDFINCH_TEST_RELEASE` to a directory containing the four packages, `updates.json` and `updates.json.sig`. The test checks the four digests and rejects a changed signature.
- Before shipping, test **Update & Restart** in disposable Windows, Mac and Linux installations. Confirm application exit, OS prompts, cancellation, retries, single-instance relaunch, saved preferences and download protection. Verify the Linux backup and recovery for unwritable or mixed-use directories.

## Additional regression coverage

Project discovery tests cover automatic discovery, manual fallback, default selection, sign-out, safe filenames, migration and storage isolation. Run **pwsh ./packaging/test-readiness.ps1** for distribution and repository checks. The Secret scan workflow uses a checksum-pinned Gitleaks CLI on pushes and pull requests.

Tray tests cover icon identity, first-run guidance, the taskbar shortcut, timer retries, Explorer recovery, close confirmation, login and taskbar fallback, settings migration and diagnostic redaction. In an interactive Windows session run `dotnet run --project tests/TraySmoke` for a native integration check. It registers and removes its own icon, checks the menu and keyboard callback, and sends a simulated Explorer restart only to its own window.

Permission tests use simulated Expo responses to exercise effective roles, limited tokens, missing permissions, navigation and startup restrictions, offline analytics, project switches, revoked permissions, diagnostic redaction and skipped billing calls.

Application management tests cover local and simulated HTTPS feeds, offline and malformed responses, update preferences, changelog display, backup validation and restore, diagnostic redaction and loading a 2.11.0 profile with a test credential. Run `./packaging/test-signing.ps1` for offline signing workflow tests. Compare installers only when both releases share the same installation identity. See the [upgrade tests](../packaging/README.md#local-feed-and-upgrade-tests).

Release 2.11 tests cover navigation groups, icons, active highlights, collapse and restore, minimum window size, compact project switching, independent favorite filters, offline access, download and unread counts, connection changes, the command palette and keyboard navigation. Tests use synthetic data and temporary preferences.

Release 2.10 tests cover account access, price and credit calculations, project isolation, paging, UTC calendar boundaries, partial data, missing historical rates, retries, cancellations, CSV formatting, background checks, budget persistence and reset, navigation, export, payment history and permission changes. The regular test suite uses simulated Expo responses and temporary storage.

Release 2.9 tests cover outcome denominators, time aggregation, local date boundaries, missing values, history pagination, chart controls, filters, failed build details, offline behavior and project changes.

Release 2.8 tests cover project discovery and pagination, selection at sign-in, switching and cancellation, missing access, empty projects, direct UUID entry, project-specific links and downloads, tray updates, saved state, isolation of alerts and history, and offline restart. These use simulated Expo responses.

Release 2.7 tests cover native tray actions and rendered QR content, startup preferences and launch entries, expiration and deduplication, saved filters, persistent alerts, clipboard summaries, cached startup and recovery, and keyboard navigation. Headless tests use temporary files, a fake login registration and simulated Expo responses.

Release 2.6 tests cover simultaneous launches, restoring the existing window, relaunch after quit, tray lifecycle and sign-out, timer-driven refresh and pop-ups while hidden, muted and excluded events, comparison selectors and differing fields, format filters, Expo link validation and browser failure, rule matching and persistence, and About navigation. The QR regression test decodes rendered Avalonia windows across multiple builds.

Release 2.5 tests cover direct Expo requests, archive isolation, token entry and restore, revoked credentials, storage failures, forget, diagnostics privacy and migration away from old server addresses. A native credential test uses a random temporary key and dummy values on Windows. Set BUILDFINCH_TEST_VAULT=1 on a Mac or Linux desktop with an unlocked keyring to run it there.

Release 2.4 tests cover theme switching, persistence, startup navigation, diagnostic outcomes and clipboard privacy. Run packaging/verify.ps1 separately for installer checks.

Release 2.3 tests cover dashboard counts and file selection, alerts, filters, settings persistence, pop-up previews, deduplication, polling, page retention and failure recovery.

Release 2.2 tests cover the queue, pause/resume, duplicate prevention, cancellation, retry, saved settings, SHA-256 verification, missing and changed files, and history across sessions. To opt into a full live transfer, set EXPO_TOKEN for the test process only and supply a project UUID, build UUID and a separately obtained SHA-256 hex digest. This downloads the entire archive to a temporary directory and removes the test copy afterward.

```sh
dotnet run --project tests/Transfer -- --live <project-uuid> <build-uuid> <expected-sha256>
```

Before shipping on each OS, check the native file picker, clipboard interoperability, and a complete download against Expo. These integrations are outside the simulated tests.
