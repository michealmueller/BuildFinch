# QuantumOps 3.3.0

QuantumOps connects directly to your Expo projects on Windows, macOS and Linux. Connect with a personal Expo token to find the projects you can access. No separate QuantumOps server, Docker, Expo CLI or local project checkout is needed to use the published app. First connection and project switching require internet access and permission to read the chosen project.

## What's new in 3.3

- Connect to list accessible Expo projects. A single result opens automatically. Choose from the list for multiple results, or use **Choose project** and enter a project UUID if listing is unavailable.
- In **Settings → Default project**, choose **Make default** to pin the current project for future launches. **Use last opened** resumes your most recent project. Switching projects leaves the pin intact. Forgetting the token removes the pin.
- Download names use the selected build’s project slug, platform, version, build number and short ID. Older records without a slug use the prefix **Expo**.
- Upgrades use neutral application identifiers. See [upgrade instructions](packaging/README.md#upgrading-from-older-installations) for existing credentials and startup entries.

This repository is proprietary. See [LICENSE](LICENSE) and the [contribution guidelines](CONTRIBUTING.md).

## What's new in 3.2

Open **Settings → Background activity**. Closing the window still quits by default. Turn on **Keep running when I close the window** to continue downloads, refresh and notifications. Choose **System tray** or **Taskbar** on Windows, or **Menu bar** or **Dock** on macOS. Linux always minimizes to keep the window reachable.

- On the first background close, choose **Keep running** to remember the choice, **Stay open** to cancel or **Quit now** to exit once. Launch QuantumOps again to restore the same window. **Quit QuantumOps** is available in Settings and in the tray menu.
- The Windows welcome banner explains how to keep the Q beside the clock. **Got it** or opening Taskbar settings from the banner dismisses it. **Open taskbar settings** remains available in Settings. Windows controls icon placement.
- **Check tray** checks registration and tries to restore a missing icon. QuantumOps checks every minute independently of Expo and retries every ten seconds after failure. On Windows it also listens for [Explorer restarts](https://learn.microsoft.com/en-us/windows/win32/shell/taskbar). If registration fails, a hidden window returns minimized. The next background close uses the taskbar until recovery.
- **Diagnostics** and **Copy report** include the last check time in UTC, registration status, recovery count for this session and current close behavior. Windows can confirm registration even for an icon in overflow. On other desktops the status reflects the request sent through Avalonia.
- Settings backups carry the destination preference. Earlier backups default to the tray. The welcome and close confirmations stay local.

## What's new in 3.1

Open **Settings → Expo permissions** to see the effective role for the active project’s owner account. A [limited Expo token](https://docs.expo.dev/accounts/programmatic-access/) can have fewer privileges than the person who created it. QuantumOps infers the role label from the strongest recognized [effective permission](https://github.com/expo/eas-cli/blob/main/packages/eas-cli/src/graphql/generated.ts) returned by Expo. It reports an unknown or unavailable role when it cannot determine one. Expo remains the authority for each request.

| Feature | What QuantumOps checks |
| --- | --- |
| Builds, Favorites and Analytics | A readable project build list. Analytics uses the same build history. A network outage allows local results. An explicit project denial clears the active catalog and returns restricted pages to Dashboard. |
| Costs and budgets | The token needs account view, admin or owner access. **Checked on use** means the account qualifies for a usage request. Expo can still deny specific billing fields. Usage loads when you open Costs or a saved budget needs checking. |
| Payment history | Owner or admin permission is required. Charges load only when you request them, and QuantumOps checks the permissions returned with the payment data. |

The app checks permissions on sign-in, project switches and full build refreshes. Disabled pages are omitted from Quick search and their shortcuts cannot open them. If Costs is your startup page but the token cannot use it, the app opens Dashboard and keeps your saved choice. When Expo denies a usage request, automatic budget checks pause until permissions change or you explicitly refresh. Use **Ctrl+R** (macOS **Command+R**) to retry after an access change.

**Run diagnostics** checks project access without requesting payment details. **Copy report** includes the role and access summary without project IDs, account names, tokens or raw Expo errors. The role and access summary stay in memory and are excluded from settings backups and the offline catalog.

## What's new in 3.0

- **About → Software updates** checks a trusted HTTPS directory or a local or shared folder at startup and daily while running. The About badge indicates a newer compatible build. **Get update** opens the package in your browser or the release folder in your file manager. You choose when to run the installer. The update client never uses your Expo token.
- **About → Release history** includes offline notes for 2.0.0 through 3.3.0.
- **Settings → Settings backup** exports a versioned JSON file with appearance, startup page, tray and sidebar preferences, automatic update preference, alert rules, refresh interval and parallel download limit. Restore previews changes and asks before applying them. Credentials, project data, saved searches, history, paths, update sources, login registration and offline cache preferences remain on the device.
- **Settings → Copy report** includes the last 12 session events with UTC times. Connection, update and download outcomes use fixed descriptions. The log is kept in memory and cleared on exit.
- **Upgrading from 2.11.0** keeps the existing user data and credential identifiers. Finish transfers and choose **Quit QuantumOps** from the tray before installing. For portable builds, quit before replacing the application files and update any login shortcut if the path changes. Leave the per-user QuantumOps data directory intact.
- **Release packaging** provides opt-in Windows signing and macOS Developer ID signing and notarization. See the [release guide](packaging/README.md#production-signing) for required identities and verification.

### Trying the local update feed

The Windows portable evaluation copy includes a local snapshot of `updates.json` beside the executable. It reports 3.3.0 as current. For a live test directory, open **About → Browse**, select the project's `dist` folder and choose **Save & check**. Packaged installations without a configured source can use the same steps. Use a trusted folder or HTTPS directory containing `updates.json` and matching package filenames. Leave the source blank and choose **Save & check** to clear it. Uncheck **Check at startup and daily** to keep only manual checks.

## Features introduced in 2.11

The sidebar groups pages into **Workspace**, **Insights** and **System**. Use the project switcher under the QuantumOps logo to switch Expo projects. The active page is highlighted in teal. Notifications shows the unread count, Downloads shows the number of active and queued transfers, and the footer shows the connection state and version. Hover over an icon for its label or shortcut.

- Click the QuantumOps logo or use **Ctrl+B** to toggle sidebar labels. The app remembers the choice on this device. Below 1200 logical pixels wide, the sidebar switches to icons. Open the drawer to see labels. Pick a page, press Escape or click outside to close it. Widening the window restores your preference.
- **Favorites** has independent search, platform and environment filters. Build actions and stars are shared with Builds. A refresh fetches older favorites online. Offline, saved favorites with available metadata remain browsable. Switching projects resets the Favorites filters. To open Favorites on launch, select it in **Settings → Open on startup**.
- Click **Quick search** or press **Ctrl+K** to find pages and actions. Type a few words, use the arrow keys to select a result and press Enter to run it. Escape dismisses the palette. Actions include switching projects, finding or refreshing builds, applying saved filters, opening comparison when two builds are available, toggling the sidebar and opening startup settings.
- Use Command in place of Ctrl on macOS. Existing shortcuts still work. **Ctrl+8** opens Favorites and **Ctrl+9** opens About. **Ctrl+F** focuses the Favorites search on that page and the Builds search elsewhere.

## Features introduced in 2.10

Open **Costs** or press **Ctrl+7** (**Command+7** on macOS). Switch between **Current project** and **Whole account**. Choose **Usage details** for the active account's Expo billing cycle, reported build usage by worker and credit allowance. The billing cycle can start partway through a calendar month.

### Understanding the figures

- **Reported usage** comes from Expo's billing pipeline for build metrics. Amounts are in USD. Credits left are the available build allowance minus reported gross build usage, floored at zero. The estimated account overage comes separately from Expo's build service estimate. It can update at a different time. Account credits and charges are never allocated to projects.
- **Month to date** estimates gross build spend before credits from the first day of the month in UTC. Each completed build uses the average cost per unit reported for its Expo billing cycle, platform and worker size. The build's worker start time determines its period, falling back to creation time. Cancellations before a worker starts count as free. Other cancellations and failures use the applicable rate. Queue length and duration do not determine prices.
- **Cost per success** divides estimated spend across all outcomes by the number of successful builds. Retries are identified by their Expo parent build. A failed retry appears under both categories and its ID counts once in total spend. Open an affected build directly in Expo.
- **Change** compares the same elapsed time last month, capped at that month's end. If historical rates are missing, the app can compare both sets of builds at today's cycle rates. This is labeled **At current rates** and only affects comparisons. Group by project, profile, platform or worker to see the largest increases first.
- **Coverage** shows how many completed builds have prices. A dash indicates unavailable data. Incomplete data suppresses affected totals, forecasts and alerts. The client reads up to 50 projects and 50 recent builds each, then up to 16 additional 50-build pages across those projects, starting with the active project. It flags incomplete history. The Expo access token must be allowed to read the relevant projects and usage fields.
- **Export CSV** writes one row per completed build in the selected scope and current UTC month, including the source, time, currency, coverage, estimate and Expo page. Missing amounts stay blank. The file includes project names and build IDs. Share it only with authorized viewers.
- **Payment history** is separate from estimates. Only owners and admins can request payment dates and status. Use **Expo receipts** to verify amounts and currency for the appropriate account. Payment history covers all services and does not establish the cost of any individual build. QuantumOps does not request receipt URLs or store usage responses on disk.

See [Expo usage-based pricing](https://docs.expo.dev/billing/usage-based-pricing/), [Expo receipts and permissions](https://docs.expo.dev/billing/invoices-and-receipts/), [Expo's generated GraphQL definitions](https://github.com/expo/eas-cli/blob/main/packages/eas-cli/src/graphql/generated.ts) and [the account usage query](https://github.com/expo/eas-cli/blob/main/packages/eas-cli/src/graphql/queries/AccountQuery.ts).

### Monthly budgets

1. Select the scope, choose **Set budget** and enter a USD amount with up to two decimal places. Use a decimal point. Choose one to ten distinct whole percentages from 1 to 100. The defaults are 80 and 100.
2. The forecast extrapolates the average daily spend through the end of the UTC calendar month after three elapsed days and at least one completed build. Forecast warnings and thresholds reached in estimated spend are separate. Each fires once per scope, month and threshold, including across restarts.
3. Checks run at setup and with successful refreshes for the active account, including automatic refresh in the tray. Turn on desktop pop-ups in Notifications to receive them. The history records the scope and threshold. Budget checks pause when offline. Budget limits and deduplication records are stored locally in `budgets.json` alongside settings. **Remove budget** stops checks for that scope. No budget changes your Expo plan or blocks builds.

## Features introduced in 2.9

Open **Analytics** or press **Ctrl+6** (**Command+6** on macOS). Select 7, 30 or 90 local calendar days, including the day of the latest refresh. Platform and environment filters on this page are independent of Builds. Analytics is also available as the startup page in Settings.

- **Outcomes** stacks finished and failed builds by creation date. Switch to **Failure rate** or **Build time** to inspect reliability or median duration. Hover over a column for its counts. The 90-day view groups three days per column.
- **Success and failure rates** use finished plus failed builds as the denominator. Active and canceled builds count toward volume only. A dash means there is no usable sample. Changes in failure rate use percentage points compared with the previous equal-length period.
- **Performance** uses successful builds. Median and nearest-rank P90 use positive Expo build durations. Average queue time includes zero. End-to-end time is creation to completion, including the wait. Each calculation skips missing or invalid measurements. The source fields are listed in [Expo's build fragment](https://github.com/expo/eas-cli/blob/main/packages/eas-cli/src/graphql/types/Build.ts).
- **Failed builds** lists recent failures with the most common Expo error codes. Select **View failure** for the exact build and its Expo link. The app does not fetch raw logs.
- Analytics starts with the active project's loaded builds and requests up to five more 20-build pages at a time. Choose **Load more history** when needed. These reads do not expand the Builds list or trigger alerts. Offline results use the available snapshot. Period comparisons are hidden until both time ranges are covered online.

## Features introduced in 2.8

### Switch Expo projects

1. Select the **@account/project** button beside the QuantumOps logo. At sign-in, paste a token and select **Choose project** if you want to start somewhere else.
2. Search for an account or project, or paste a full Expo project UUID. **Reload** checks Expo again. Recent projects remain selectable when discovery is unavailable.
3. Select **Open project**. QuantumOps checks the project ID and retrieves the first page before switching. If access fails, the previous dashboard stays available. A project with no builds opens with an empty dashboard.

The app uses one OS-stored token for all projects available to that token. Discovery uses Expo's [account membership fields](https://github.com/expo/eas-cli/blob/main/packages/eas-cli/src/graphql/types/Actor.ts) and [paginated project lists](https://github.com/expo/eas-cli/blob/main/packages/eas-cli/src/graphql/generated.ts). Only the selected project is polled. The app remembers up to 12 successfully opened projects in `projects.json`, with the last selection first. Forgetting the token removes that list and offline catalogs.

Favorites, saved filters, offline catalogs, alert history and unread counts are separate for each project. Recognized single-project upgrades keep their original storage locations. New projects use `projects/<project-id>/` under the local QuantumOps folder. Appearance, refresh interval, notification rules and download preferences apply across projects.

Switching resets current filters, closes the previous QR window and updates the tray shortcuts. Queued and active transfers remain tied to their original project. Downloads shows the shared queue and the selected project's history. Clearing history only affects the selected project. Retry from the original project.

## Features introduced in 2.7

- **Tray shortcuts** · Right-click the Q and choose **Latest Android** or **Latest iOS**. Each submenu targets the newest finished, unexpired archive for that platform in the loaded results. Check its environment, version and format before downloading. Copy a link, open Expo or display a standalone QR window. Downloads use the normal picker, queue and integrity checks.
- **Launch at login** · In **Settings → Startup & offline**, choose **Launch QuantumOps at login** and optionally **Start in the tray at login**. Both default to off. Regular launches still open the window. Login uses the current published executable and the [Windows user Run key](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys), a [per-user macOS LaunchAgent](https://developer.apple.com/library/archive/documentation/MacOSX/Conceptual/BPSystemStartup/Chapters/CreatingLaunchdJobs.html) or a [Linux desktop autostart entry](https://specifications.freedesktop.org/autostart-spec/latest/). Turn it off before removing or moving a portable copy. Linux keeps a minimized taskbar entry.
- **Expiration warnings** · Check remaining availability in Builds, Dashboard and Details. A favorite with a known expiration date gets one warning during its final 48 hours, including across restarts. The app checks known dates every minute while running. Refresh checks up to four older favorites in rotation outside the loaded results. Use **Notifications** or the **Favorite expiring** rule to control alerts.
- **Saved filters** · In Builds, set filters and search text, then use **Saved filters → Save current**. Save under the same name to replace a preset. Apply, delete or reset from the same dialog. Favorites-only mode is included. Presets and their search terms stay in `filters.json` on this device.
- **Notification history** · The latest 50 alerts, build IDs, unread count and expiration reminders persist locally in `activity.json`. Select **View build** for details. If a build has left the list, QuantumOps will try to retrieve it by ID when online. Clearing notifications preserves expiration deduplication.
- **Copy summary** · Choose **Details + QR → Copy summary** for a message containing platform, version, build number, environment, status, format, commit message when available and the validated Expo page. Review the text before sharing. QuantumOps only copies to your clipboard.
- **Offline browsing** · Opt in under **Settings → Startup & offline**. Up to 100 loaded builds are saved in `catalog.json` in the local QuantumOps folder. This excludes the token, signed archive URLs, commit messages and author names. A saved Expo credential and a successful online load are required first. If Expo is unreachable on launch, the app shows the saved time and disables downloads and paging until a successful refresh. A rejected login does not open the cache. Turning off the option or forgetting the token clears the catalog.
- **Keyboard shortcuts** · Use Ctrl on Windows and Linux, or Command on macOS. Press the modifier with F to search, R to refresh, D for Downloads, comma for Settings, K for Quick search, B to toggle the sidebar, or 1–9 for Dashboard, Builds, Downloads, Notifications, Settings, Analytics, Costs, Favorites and About respectively. F5 refreshes and Escape closes a dialog.

## Features introduced in 2.6

- **Single instance** · Launch QuantumOps again to bring your existing window forward, including when it is hidden in the tray or minimized. Your page, active transfers and refresh timer stay in place. Use **Quit QuantumOps** to end the session before starting a new one.

- **Tray** · In Settings, enable **Keep running when I close the window** to keep polling and downloading in the background. The default remains off. The tray menu offers Show QuantumOps, Refresh builds and Quit QuantumOps. On Linux, closing with this option enabled minimizes the window so the taskbar remains available on desktops without a tray host. Quitting cancels outstanding transfers. Forget token always exits after successful removal.
- **Build comparison** · In Builds, select **Compare builds** and choose any two loaded builds. You can also use **Details + QR → Compare with…** to start with a specific build. The comparison takes a snapshot when opened. It highlights changed metadata, shows commit hashes and messages, and can hide matching fields. Reopen to see later refreshes.
- **Installable builds** · Choose **All formats → Installable** on Builds to see finished, unexpired Android APKs and internal iOS IPAs. Other options filter by file type. Device eligibility, signing and Android version restrictions still apply. See [Expo internal distribution](https://docs.expo.dev/build/internal-distribution/).
- **Open in Expo** · Open the exact build page in the default browser from its details or either comparison column. The link, clipboard and QR code use the same validated Expo page. The browser may require a separate Expo login.
- **Custom notifications** · Choose **Notifications → Custom rules**, select an event, platform and environment and click **Add rule**. For example, select Build completed, Android and Production. Any matching rule triggers one event, including when multiple rules match. A build that finishes between polls counts as completed. New build matches newly discovered pending or running builds. Rules replace the standard event and environment toggles for both builds and downloads. Remove the last rule to restore your previous selections. Refresh interval and desktop pop-up preferences always apply.
- **About** · Go to **Settings → About QuantumOps** for the version, runtime, system, release highlights and storage information.

### Finding the Windows tray icon

Look for the mint Q beside the clock or under the **Show hidden icons** arrow. If the arrow is missing, right-click the taskbar and choose **Taskbar settings → Other system tray icons**. Enable QuantumOps to keep it visible, or turn on **Hidden icon menu** to use the arrow. QuantumOps 3.2 uses a stable [Windows tray identifier tied to the executable path](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/ns-shellapi-notifyicondataw). Keep portable builds in the same folder across upgrades. The first upgrade to 3.2 or moving the app may require enabling the Q again. See [Microsoft’s taskbar guide](https://support.microsoft.com/en-us/windows/experience/personalization/customize-the-taskbar-in-windows).

Click the Q to restore the window. Right-click it for **Show QuantumOps**, **Refresh builds** or **Quit QuantumOps**. Background refresh requires a nonzero interval in Notifications. A refresh with no new matching events is silent. QuantumOps shows its own six-second pop-ups and saves the most recent 50 events in Notifications.

## First launch

1. Select **Get a token** to open [Expo access tokens](https://expo.dev/settings/access-tokens) in your browser. Use your own account. Limit access to the appropriate Expo account and the lowest role that allows build listing and downloads. See [Expo's token guidance](https://docs.expo.dev/accounts/programmatic-access/).
2. Paste the token into the masked field and select **Connect to Expo**. QuantumOps verifies access to the project's first page of builds before remembering the token. The app reuses that page to populate the dashboard.
3. Subsequent launches use Windows Credential Manager, macOS Keychain or Linux Secret Service under your OS account. Linux needs libsecret-1.so.0 and an unlocked Secret Service provider such as GNOME Keyring. If saving fails, a banner explains that the new token is temporary. No plaintext fallback is used.
4. **Settings → Forget token** removes the local credential, recent project list and offline catalogs, then closes the app. Finish or cancel active downloads first. This leaves downloaded files, history and favorites intact. On startup you can also retry, forget or replace an invalid saved token. To revoke a token on Expo, use the Expo access tokens page.

The desktop ignores old API addresses, QUANTUMOPS_API, EXPO_TOKEN and .env. It does not import or erase credentials from an old development setup. Only the Expo GraphQL endpoint receives the bearer token. The archive request uses a separate HTTP client. Links and QR codes use the Expo build page.

## Installers

The 3.3.0 test packages are in `dist/`. Each contains the desktop client and its .NET runtime. The separate desktop launch instructions below are for development.

| Target | Package | Install location |
| --- | --- | --- |
| Windows x64 | QuantumOps-3.3.0-win-x64.msi | Program Files with a Start menu shortcut |
| Linux x64 | QuantumOps-3.3.0-linux-x64.tar.gz | Extract and run `./QuantumOps/QuantumOps` |
| macOS 15+ on Apple silicon | QuantumOps-3.3.0-osx-arm64.pkg | /Applications/QuantumOps.app |
| macOS 15+ on Intel | QuantumOps-3.3.0-osx-x64.pkg | /Applications/QuantumOps.app |

These packages are for evaluation. The MSI lacks an Authenticode signature. The Mac app bundles have local ad hoc signatures. The PKGs lack Developer ID signing and notarization. OS trust checks may block them. See [packaging and release checks](packaging/README.md) before distributing.

## Settings and diagnostics

1. Choose **Settings** to change appearance immediately. System follows the OS. Light and Dark override it. Dashboard opens by default. Choose a different startup screen here. These selections are saved automatically.
2. **Run diagnostics** checks Expo build access and latency. **Copy report** excludes URLs, file paths, raw exception messages, project names, credentials and commit text.
3. Appearance and startup page are stored under QuantumOps/settings.json in the current user's local application data folder. Notification and download preferences remain on their respective screens, linked from Settings. Existing favorites and history are preserved.

## Desktop

Launch `desktop/bin/windows-portable/QuantumOps.exe` from its published directory on Windows x64. Keep the files in that directory together. For Linux, extract the release archive and run the QuantumOps executable in its extracted directory.

With the .NET 10 SDK, run from source or publish for the target machine (replace win-x64 with linux-x64, osx-arm64 or osx-x64 as appropriate).

```sh
dotnet run --project desktop
dotnet publish desktop -r win-x64 -c Release --self-contained -o desktop/bin/windows-portable
```

Search and filters apply to loaded rows. Load older builds adds another 20. Refresh returns to the newest page. Copy link copies an Expo build page subject to Expo access settings. Download saves an archive directly from Expo using a temporary file in the chosen folder.

### Dashboard and notifications

New profiles open on Dashboard and refresh every five minutes. Existing saved choices take precedence.

- **Dashboard** summarizes all loaded rows, independent of filters. It shows the latest available file per environment, platform and format, running builds, recent failures and project download history. Load older pages in Builds to expand the selection. Open Details + QR or download directly from the dashboard.
- **Notifications** keeps up to 50 recent events on this device. Opening this screen marks events read. Clearing the list keeps the current build baseline, so old events do not repeat. Build alerts start after the first successful refresh, not when loading older pages. Multiple changes from a single refresh share one desktop pop-up.
- Choose build events, download outcomes and environments in Notifications. Desktop pop-ups are six-second QuantumOps windows while the app is open, including when minimized. Use **Test pop-up** to preview one without adding a history entry. Disabling pop-ups keeps selected events in the app. Local preferences are stored in QuantumOps/notifications.json under the user's local application data directory.
- Automatic refresh defaults to five minutes. Select Off, 30 seconds, one minute, two minutes or five minutes in Notifications. A refresh updates loaded pages together, skips overlapping requests and retains the last successful snapshot if Expo is unavailable. Each poll also checks up to four known running builds that have left the loaded pages. The app checks for changes while open. Builds that appear and leave the loaded pages between checks may be missed.
- Manual Refresh loads the latest page even with automatic refresh off. Use the refresh timestamp to distinguish the last successful check from stale data.

### Exploring builds

- **Details + QR** opens the selected build's metadata and locally generated QR code. Scan it to open the same Expo page as Copy link. It never embeds an API token or archive URL. Expo may require sign-in. Press Escape or Close to return.
- **Environment** groups profile prefixes, so production and production-apk both appear under Production. Development and Preview remain separate even when the Expo channel is identical. Unrecognized profiles appear under Other. Staging is available for future staging profiles.
- **Favorites** uses the star beside each platform. The checkbox shows starred builds, including older entries fetched by ID. Favorites persist per project in the user's local application data directory under QuantumOps/favorites. Only build IDs are stored.

### Download manager

Select **Download** on a build and choose a destination. The **Downloads** page shows the queue while you keep browsing builds.

- Use **Parallel downloads** to select one to four active transfers. The default is two. Lowering the limit lets current transfers finish. **Choose folder** changes where the Save As dialog starts.
- Active transfers show progress, speed and an estimated time when the size is known. Pause stops reading the open response and keeps its slot. If the connection times out, use Retry to start again. Quitting QuantumOps cancels unfinished transfers. The queue does not resume across restarts.
- Duplicate active builds and simultaneous writes to the same path are blocked. **Saved locally** indicates a previous download with a file still present. Use **Verify** in History to check its contents.
- History keeps the latest 200 completed, failed and canceled transfers in the user's local application data directory under QuantumOps/downloads.json. It stores file paths, build identifiers, timestamps, transfer results and preferences. **Clear history** forgets the entries and their checksums and leaves downloaded files on disk. Retry and Download again prompt for a destination and require the original project to be active.
- At download time the client requests fresh metadata and checks project, build ID, expiration, status, file type and archive host. It checks nonempty content, length when reported, and SHA-256 of the received bytes against a separate read of the temporary file before moving it into place. History retains the digest for later verification. Only historical downloads through the old service may have a server receipt.
- Verification checks transfer and disk integrity. It cannot authenticate the publisher or detect an already corrupted upstream file without an independent reference digest.

## Tests

Run locally from the project root with the .NET 10 SDK. With only .NET 11 installed, set `$env:DOTNET_ROLL_FORWARD='Major'` for the PowerShell session to allow the .NET 10 tests to run on runtime 11. If the machine has no package source configured, add `-p:RestoreSources=https://api.nuget.org/v3/index.json` to each command.

```sh
dotnet test tests/QuantumOps.Tests --collect:"XPlat Code Coverage"
dotnet run --project tests/Transfer
```

Alternatively, run both suites in an isolated .NET 10 SDK container. Neither route needs a running API, Expo credentials or a graphical session.

```sh
docker compose -f compose.test.yaml run --rm tests
```

- API tests use ASP.NET TestServer and simulated Expo and archive responses. They cover configuration, pagination, public links, project checks, credential isolation and download errors.
- Desktop tests cover labels, filenames, file integrity and cleanup. Headless Avalonia tests use the real window with a test clipboard and a simulated save location to exercise filters, refresh, paging, copy, progress and cancellation.
- The separate transfer harness uses an actual loopback HTTP server. Its checks are outside the xUnit coverage report.
- Release 2.1 tests decode the actual PNG with ZXing, exercise details, filters and favorites, and check that older favorites cannot cross project boundaries.

Release 3.3 tests cover automatic discovery, manual fallback, default selection, sign-out, safe filenames, migration and storage isolation. Run **pwsh ./packaging/test-readiness.ps1** for distribution and repository checks. The Secret scan workflow uses a checksum-pinned Gitleaks CLI on pushes and pull requests.

Release 3.2 tests cover icon identity, first-run guidance, the taskbar shortcut, timer retries, Explorer recovery, close confirmation, login and taskbar fallback, settings migration and diagnostic redaction. In an interactive Windows session run `dotnet run --project tests/TraySmoke` for a native integration check. It registers and removes its own icon, checks the menu and keyboard callback, and sends a simulated Explorer restart only to its own window.

Release 3.1 tests use simulated Expo responses to exercise effective roles, limited tokens, missing permissions, navigation and startup restrictions, offline analytics, project switches, revoked permissions, diagnostic redaction and skipped billing calls.

Release 3.0 tests cover local and simulated HTTPS feeds, offline and malformed responses, update preferences, changelog display, backup validation and restore, diagnostic redaction and loading a 2.11.0 profile with a test credential. Run `./packaging/test-signing.ps1` for offline signing workflow tests. Use `./packaging/verify.ps1 -UpgradeFrom 3.2.0` to compare installers in `dist`.

Release 2.11 tests cover navigation groups, icons, active highlights, collapse and restore, minimum window size, compact project switching, independent favorite filters, offline access, download and unread counts, connection changes, the command palette and keyboard navigation. Tests use synthetic data and temporary preferences.

Release 2.10 tests cover account access, price and credit calculations, project isolation, paging, UTC calendar boundaries, partial data, missing historical rates, retries, cancellations, CSV formatting, background checks, budget persistence and reset, navigation, export, payment history and permission changes. The regular test suite uses simulated Expo responses and temporary storage.

Release 2.9 tests cover outcome denominators, time aggregation, local date boundaries, missing values, history pagination, chart controls, filters, failed build details, offline behavior and project changes.

Release 2.8 tests cover project discovery and pagination, selection at sign-in, switching and cancellation, missing access, empty projects, direct UUID entry, project-specific links and downloads, tray updates, saved state, isolation of alerts and history, and offline restart. These use simulated Expo responses.

Release 2.7 tests cover native tray actions and rendered QR content, startup preferences and launch entries, expiration and deduplication, saved filters, persistent alerts, clipboard summaries, cached startup and recovery, and keyboard navigation. Headless tests use temporary files, a fake login registration and simulated Expo responses.

Release 2.6 tests cover simultaneous launches, restoring the existing window, relaunch after quit, tray lifecycle and sign-out, timer-driven refresh and pop-ups while hidden, muted and excluded events, comparison selectors and differing fields, format filters, Expo link validation and browser failure, rule matching and persistence, and About navigation. The QR regression test decodes rendered Avalonia windows across multiple builds.

Release 2.5 tests cover direct Expo requests, archive isolation, token entry and restore, revoked credentials, storage failures, forget, diagnostics privacy and migration away from old server addresses. A native credential test uses a random temporary key and dummy values on Windows. Set QUANTUMOPS_TEST_VAULT=1 on a Mac or Linux desktop with an unlocked keyring to run it there.

Release 2.4 tests cover theme switching, persistence, startup navigation, diagnostic outcomes and clipboard privacy. Run packaging/verify.ps1 separately for installer checks.

Release 2.3 tests cover dashboard counts and file selection, alerts, filters, settings persistence, pop-up previews, deduplication, polling, page retention and failure recovery.

Release 2.2 tests cover the queue, pause/resume, duplicate prevention, cancellation, retry, saved settings, checksum receipts, missing and changed files, and history across sessions. To opt into a full live transfer, set EXPO_TOKEN for the test process only and supply a project UUID, build UUID and a separately obtained SHA-256 hex digest. This downloads the entire archive to a temporary directory and removes the test copy afterward.

```sh
dotnet run --project tests/Transfer -- --live <project-uuid> <build-uuid> <expected-sha256>
```

Before shipping on each OS, check the native file picker, clipboard interoperability, and a complete download against Expo. These integrations are outside the simulated tests.

## Legacy API for 2.4.x only

The following developer instructions are for older clients. The 3.3 desktop uses the shared GraphQL definitions from api/Expo.cs at compile time. It does not host a server, call localhost, or depend on the ASP.NET runtime.

### Local API

To build with the installed SDK and run only the ASP.NET runtime in Docker, use the following commands.

```sh
dotnet publish api -c Release -p:UseAppHost=false -o api/bin/runtime
docker build -t quantumops2-api -f api/Dockerfile.runtime api/bin/runtime
docker compose up -d --no-build api
```

Run Docker Desktop in Linux container mode or use Docker Engine with Compose. From the project root run

```sh
docker compose up --build -d
```

Open [health](http://127.0.0.1:5080/health), [projects](http://127.0.0.1:5080/projects) or [sample builds](http://127.0.0.1:5080/projects/sample/builds?offset=0&limit=20). No host .NET SDK is required. Set QUANTUMOPS_PORT to override 5080. Stop with `docker compose down`.

### Legacy API with live Expo data

For local development, copy `.env.example` to `.env` beside `compose.yaml` if it does not already exist. Set EXPO_PROJECT_ID to the project's UUID and EXPO_TOKEN to an authorized [Expo access token](https://docs.expo.dev/accounts/programmatic-access/) only in `.env`. Run `docker compose up -d` after changing it. The file is ignored by Git but stored in plaintext. Never share the file or the output of `docker compose config`, which can include the resolved token.

Alternatively, keep credentials off disk by setting both variables in your shell before starting Compose. Shell variables take precedence over the local file. In PowerShell 7 use

```powershell
$env:EXPO_PROJECT_ID = Read-Host 'Expo project UUID'
$env:EXPO_TOKEN = Read-Host 'Expo token' -MaskInput
docker compose up --build -d
Remove-Item Env:EXPO_TOKEN
Remove-Item Env:EXPO_PROJECT_ID
```

Use GET /projects/{projectId}/builds with the ID returned by /projects. The optional offset starts at 0 and limit defaults to 20 (1–50). With both variables absent, the API returns sample data. Partial configuration prevents startup. Health reports the configured mode, not Expo connectivity.

This prototype uses the [GraphQL query pattern in EAS CLI](https://github.com/expo/eas-cli/blob/main/packages/eas-cli/src/graphql/queries/BuildQuery.ts). The schema can change. One project is configured at a time. GET /projects/{projectId}/builds/{buildId}/download checks project membership and streams the file without exposing the archive URL.

Keep the local API on loopback. Local processes can read the catalog and Docker administrators can inspect runtime environment variables. Remove the container with `docker compose down` after live testing. Use managed secrets and an authenticated gateway before team deployment.
