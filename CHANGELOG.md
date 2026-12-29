# BuildFinch release history and reference

These notes describe the versions in which features shipped. See the [user guide](wiki/Home.md) for current instructions.

## 3.10.1 BuildFinch installers

- Windows, macOS and Linux package filenames now start with BuildFinch, including the Microsoft Store package. Existing settings and downloads stay in place.
- Standalone users on 3.10.0 or earlier need to [install manually once](wiki/Installation.md). Microsoft Store installations update through the Store.

## 3.10.0 BuildFinch

- QuantumOps is now BuildFinch. Look for the mint finch in the desktop app, tray and installer.
- Follow an Android build from the queue to an available APK on the new homepage.
- Standalone users on 3.9.5 and earlier need to [install manually once](wiki/Installation.md) after the GitHub repository move. Existing profile paths, package filenames and application identifiers are unchanged.

## 3.9.5 Downloads and reliability

- Configure automatic downloads in Downloads. Saved project rules carry over. Distinct builds that finish between refreshes can share a creation time without missing a download.
- Follow previously seen pending builds beyond the latest 20 in watched projects. Limit the history kept in memory for completed builds.
- See clearer failure suggestions and the last 20,000 readable log lines within the download limit. Open partial logs in Expo for more context.
- Reach controls in smaller windows by scrolling. The simplified dashboard keeps build totals, watched projects, available downloads and failures.
- Build Command Center and Release Center are deferred pending adoption feedback. Starting builds through a local CLI is removed. Cancel and retry remain in build details. Existing review data stays on disk.

## 3.9.4 Multi-project dashboard

- Watch up to five Expo projects together, review recent activity and receive cross-project alerts without switching workspaces.

## 3.9.3 Build controls

- Cancel active builds, retry failed Android or iOS builds and start builds from a trusted local project using EAS CLI.

## 3.9.2 Failure diagnostics

- Find likely causes of failed builds, review suggested fixes and see recurring failures across loaded builds.

## 3.9.1 Build logs

- Search Expo build logs, highlight errors and export filtered text from the build details window.

## 3.9.0 Build Command Center

- Follow queued and running Expo builds on Dashboard with live elapsed time, build stages and available wait estimates.

## 3.8.5 Release Center refinements

- Choose target platforms, pin releases, search custom tags and see when automatic downloads are paused. QA checks now account for failed builds.

## 3.8.4 Build automation

- Opt into automatic downloads by platform and environment, configure completion alerts and review older downloads before removal.

## 3.8.3 Release assistant

- Prepare store notes and copy or export a release report with platform details, readiness and QA progress.

## 3.8.2 Build intelligence

- See reliability, recurring Expo errors and changes in failure rate and build time for each platform and profile.

## 3.8.1 Release checklists

- Customize QA checks, track testing status and keep release notes and private annotations for each version.

## 3.8.0 Release Center

- Review Android and iOS builds by version and environment, spot missing or expiring packages and compare earlier releases.

## 3.7.4 Session privacy and retention

- Enable session-only mode in Privacy Center and restart to keep your saved profile separate.
- Choose how long to retain service history and see a breakdown of storage by file type.
- Reduce background wakeups between domain checks and combine dashboard refreshes.

## 3.7.3 Availability and printable reports

- Review weekly and monthly service availability over rolling 7-day and 30-day periods.
- Compare performance between the first and second halves of each period and export CSV, JSON or PDF.
- Save a printable redacted Domain Health report as PDF.

## 3.7.2 Incident history

- Track ongoing and resolved outages with failure counts and observed duration.
- Review mean time to recovery and a history of maintenance settings and manual mutes.
- Save local incident notes and export a JSON report from Service Monitor.

## 3.7.1 Scheduled domain monitoring

- Schedule checks hourly, every six hours or daily and keep 1, 7 or 30 days of local history.
- Compare saved checks and optionally receive desktop alerts when DNS or email policies change.
- Get certificate and optional registry expiration reminders. Clear history in Privacy Center.

## 3.7.0 Operations dashboard

- See service health, outages, recoveries and upcoming certificate and domain expirations on Home.
- Customize dashboard widgets, open pinned tools and compare sampled uptime and response times.
- Review recent failures from loaded Expo builds and local download history.

## 3.6.12 Domain Health advanced checks

- Compare DNS answers and cache lifetimes across the device, Cloudflare and Google.
- Check BIMI, MTA-STS and TLS-RPT records. Optionally fetch the MTA-STS policy and compare its rules with published mail servers.
- Opt in to DNSSEC results from Google Public DNS and registry expiration dates via RDAP. Redacted reports omit names and record values.

## 3.6.11 Service Monitor history and alerts

- Start recurring HTTPS checks directly from Domain Health with Add to Service Monitor.
- Compare sampled uptime over 24 hours, 7 days and 30 days and chart mean HTTP response times in History.
- Set certificate warnings to 7, 14, 30 or 60 days and schedule daily maintenance windows while checks continue.

## 3.6.10 Domain Health dashboard

- Review grouped DNS, email, HTTPS and IP reputation results with suggested next steps. Copy individual DNS values on demand.
- Inspect the certificate chain and common security headers on the initial HTTPS response.
- Run checks again to compare DNS records, policy findings and certificates in memory.

## 3.6.9 Email diagnostics

- Trace SPF includes and redirects, detect cycles and check the shared lookup limit. Expand macros with optional sender inputs.
- See whether DMARC comes from the selected domain or a parent and which policy applies.
- Inspect DKIM key formats, RSA sizes and email signing restrictions. Redacted reports omit sender details and DNS records.

## 3.6.8 Domain Health and connectivity

- Review DNS records, mail policies and HTTPS certificate expiry from Home. Optionally compare answers with Cloudflare and Google.
- Check a public sending IPv4 address with PSBL and DroneBL on demand. Preview a redacted report before copying or saving JSON.
- Run Network Diagnostics from Home to check DNS, proxy routing and HTTPS. Copy a report that omits addresses.
- Review service response trends, time since the first failure and last success. Recheck failed services, mute alerts for one hour and spot possible connection problems across hosts.
- Open Settings → Privacy Center to review local storage and clear selected histories and cached catalogs.
- Retry failed downloads in a folder you choose. Locate moved files by checksum and see transfer speed and estimated time on a dedicated line.
- See live service health and queue counts on Home, with mint progress indicators during checks and downloads.

## 3.6.7 Everyday improvements

- Press **F1** for the current page’s Wiki guide. Open **About → Keyboard shortcuts** to search by action or key.
- Review the release summary on Home and dismiss it for this version.
- See sampled uptime, average HTTP response time and the next scheduled check in Service Monitor.
- Convert Unix timestamps and ISO dates in both directions. Copy UTC, local time, seconds or milliseconds.
- Search download history, filter by outcome and copy the SHA-256 recorded at download time.

## 3.6.6 Home improvements

Click a tool card or its **Open** button to launch it. A mint outline and soft shadow highlight the card under your pointer. Use the pushpin to keep a tool at the top of Home. A filled pin marks a favorite.

Press **Ctrl+F** (**Command+F** on macOS) to search tools by name or purpose. The shortcut hint turns into a clear button as you type. Select it to restore the full list and keep typing in the search box.

## 3.6.5 Midnight Mint

Dark mode now pairs near-black backgrounds with mint buttons, highlights and navigation. The app and tray icons and the update banner use the same colors. Choose **Settings → Appearance → Dark**, or keep **System** to follow your desktop. Your existing appearance setting carries over.

The redesigned [QuantumOps website](https://michealmueller.github.io/BuildFinch/) includes an interactive feature tour and suggests a download for your platform. On macOS, choose Apple silicon or Intel.

## 3.6.4 Service Monitor

Group services by environment, search by name or URL, and filter by status. Use **Check** on a single service to see whether it has recovered. Each service can have its own slow response threshold, timeout and number of consecutive failures before a desktop alert. Existing services keep their settings and history. See the [Service Monitor guide](#service-monitor).

## 3.6.3 test maintenance

QuantumOps now uses xUnit v3 for automated tests, including headless desktop checks. The migration removed five deprecated test packages. Desktop features and runtime dependencies are unchanged. See the [test results](docs/TESTING.md#xunit-v3-migration-sec-002).

## 3.6.2 Service Monitor

Choose **Rename** in [Service Monitor](#service-monitor) to change a service’s name while keeping its history and ongoing checks. Pausing or removing a queued service now prevents its pending check from starting as a slot opens.

## 3.6.1 system navigation

Home, Quick search and the System section are available before connecting to Expo and inside every tool. On narrow windows, use the sidebar icons or expand the drawer to see their labels.

- **Notifications** shows activity and links to updates that are ready to install.
- **Updates** contains version checks, downloads, restart, scheduling, update sources, security, history and rollback. Microsoft Store installations show Store guidance here.
- **Settings** contains app preferences, background activity, backups and diagnostics. Expo account actions appear after connecting.
- **About** contains the installed version, runtime, offline release notes, license and acknowledgments.

Use **Ctrl+U** to open Updates, **Ctrl+K** for Quick search and **Ctrl+F** to focus the Home search box. Use Command instead of Ctrl on macOS.

## 3.5.4 release verification

GitHub Actions now attaches the Microsoft Store package to each release draft
and verifies all eight files before the release is ready for review.

For a standalone Windows installation, download the **MSI** from
[GitHub Releases](https://github.com/michealmueller/BuildFinch/releases).
Starting with 3.5.3, releases also include an unsigned x64 **MSIX** for
maintainers to submit manually through Partner Center.

Microsoft Store installations receive updates through the Store. The GitHub
update and rollback instructions below apply to standalone installations.

3.5.2 is the first release with an update manifest signed by GitHub Actions. If you have 3.5.1, use **About → Check for updates**. If you missed 3.5.1, install the latest version manually from [GitHub Releases](https://github.com/michealmueller/BuildFinch/releases) once to resume automatic updates.

Maintainers can review the [installer pipeline and draft process](packaging/README.md#signed-github-updates).

## What's new in 3.5

- **Updates → Update security** shows the signed manifest result, downloaded file size and SHA-256 check, and installer publisher status. **Settings → Run diagnostics** also checks the running app. The report omits identities, paths and download links.
- **Require a trusted publisher** blocks unsigned Windows and macOS installers, including rollback packages. It is off by default and stored only on this device. With it off, an unsigned installer can pass when the signed manifest lists no publisher and the package matches. An invalid signature, mismatched publisher or unavailable verifier blocks installation in either mode. Linux uses the signed manifest and package hash. These checks apply to in-app GitHub installation. Files you open manually are outside the updater.
- **Updates → Update history** keeps the latest 50 events on this device, including the first observed launch, verified downloads, successful installs and failures. Times are local. A confirmed installation is dated when QuantumOps next starts. Older installation dates cannot be reconstructed.
- When an update is ready, **Notifications → Review update** opens Updates. One desktop alert per version respects the existing desktop pop-up setting. You still choose when to install.

### Recover a previous version

Use **Updates → Roll back to a previous version** after completing build downloads. This release targets **3.6.5**. The rollback button starts the operation, including closing QuantumOps. Both versions must remain available from GitHub for Windows recovery. A local 3.6.6 test build cannot remove the installed version without a matching published fallback. Older releases may lack fixes or newer security controls.

On Windows, QuantumOps verifies both MSIs, checks the installed product identity, then removes the current version and runs the previous installer. If installation fails or is canceled, the worker attempts to reinstall the current version. Complete any Windows prompts. If both installers fail, the verified packages are in `%LOCALAPPDATA%\QuantumOps\updates`. On macOS, finish the previous package in Installer. Linux uses the dedicated directory replacement and restores the backup if startup fails. Rollback skips the version you left on automatic checks. A manual check can offer it again.

See the [release checklist](packaging/README.md#signing-readiness-and-release-validation) for publisher prerequisites and release validation.

## What's new in 3.4

**Automatic updates from [GitHub Releases](https://github.com/michealmueller/BuildFinch/releases)** are available without a GitHub account or token. If you have 3.3.2 or earlier, install the latest version manually once. The older updater cannot follow GitHub download redirects.

1. No setup is required. QuantumOps checks GitHub on startup and daily, then downloads verified updates in the background. To change this, open **Updates → Update settings**. Existing custom sources and explicit opt-outs are preserved. Choose **Use GitHub → Save & check** to switch.
2. Select **Daily** or **Weekly** for a startup check and regular checks while the app is open, including in the tray. **Manual** disables scheduled checks. **Save & check** checks immediately.
3. The Updates badge indicates a newer stable version for your platform. The Signature card shows the package, download progress and verification status. Choose **Remind me tomorrow** to delay for 24 hours or expand **What's new** (or **Version options**) to **Skip version**. **Check for updates** brings a dismissed update back.
4. **Auto-download updates** is on by default. Starting in 3.4.1, turning it back on starts an available GitHub update immediately. Skipped and deferred versions stay dismissed until the next eligible check. You can cancel a transfer or turn this option off and use **Download update** instead. QuantumOps checks the signed manifest and verifies the file's size and SHA-256. Retry a failed transfer to download a fresh copy. Completed downloads are checked again before use.
5. Select **Update & Restart** when your Expo downloads have finished. This also downloads the package if needed. Approve the Windows or macOS installer when prompted. QuantumOps quits for setup and the installer reopens it after a successful interactive upgrade. On Linux, the updater replaces a dedicated writable `QuantumOps` directory containing only the four supplied files, keeps a sibling backup and starts the new executable. For a custom or system-managed installation, upgrade manually.

Installation always needs your approval. The release manifest signature is separate from Windows publisher signing and Apple notarization. If an installer is canceled, reopen QuantumOps and check **Updates** for recovery information. **Settings → Copy report** includes update outcomes without private download URLs. GitHub may limit anonymous requests. Try again later if this happens.

## What's new in 3.3

- **3.3.2** opens QuantumOps at the end of an interactive Windows or macOS installation.
- **3.3.1** keeps the full `.tar.gz` extension on downloaded archives. The source tree now contains only the standalone desktop application, its tests and supporting files.
- Connect to list accessible Expo projects. A single result opens automatically. Choose from the list for multiple results, or use **Choose project** and enter a project UUID if listing is unavailable.
- In **Settings → Default project**, choose **Make default** to pin the current project for future launches. **Use last opened** resumes your most recent project. Switching projects leaves the pin intact. Forgetting the token removes the pin.
- Download names use the selected build’s project slug, platform, version, build number and short ID. Older records without a slug use the prefix **Expo**.
- Upgrades use neutral application identifiers. See [upgrade instructions](packaging/README.md#upgrading-from-older-installations) for existing credentials and startup entries.

## License

Starting with 3.3.2, you can use, modify and redistribute QuantumOps under the
[MIT License](LICENSE). Include the copyright and permission notices with copies
or substantial portions of the software. Third-party components retain their
own licenses. See the [contribution guidelines](CONTRIBUTING.md).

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

The app checks permissions on sign-in, project switches and full build refreshes. Disabled pages are omitted from Quick search and their shortcuts cannot open them. If Costs is your Expo opening page but the token cannot use it, the app opens Dashboard and keeps your saved choice. When Expo denies a usage request, automatic budget checks pause until permissions change or you explicitly refresh. Use **Ctrl+R** (macOS **Command+R**) to retry after an access change.

**Run diagnostics** checks project access without requesting payment details. **Copy report** includes the role and access summary without project IDs, account names, tokens or raw Expo errors. The role and access summary stay in memory and are excluded from settings backups and the offline catalog.

## What's new in 3.0

- **Updates → Update settings** also supports manual installation from a trusted folder or HTTPS directory. See [automatic updates](#whats-new-in-34).
- **About → Release history** includes offline notes for 2.0.0 through 3.6.6.
- **Settings → Settings backup** exports a versioned JSON file with appearance, startup page, tray and sidebar preferences, automatic update preference, alert rules, refresh interval and parallel download limit. Restore previews changes and asks before applying them. Credentials, project data, saved searches, history, paths, update sources, login registration and offline cache preferences remain on the device.
- **Settings → Copy report** includes the last 12 session events with UTC times. Connection, update and download outcomes use fixed descriptions. The log is kept in memory and cleared on exit.
- **Upgrading from 2.11.0** keeps the existing user data and credential identifiers. Finish transfers and choose **Quit QuantumOps** from the tray before installing. For portable builds, quit before replacing the application files and update any login shortcut if the path changes. Leave the per-user QuantumOps data directory intact.
- **Release packaging** provides opt-in Windows signing and macOS Developer ID signing and notarization. See the [release guide](packaging/README.md#production-signing) for required identities and verification.

### Trying the local update feed

Put `updates.json` and the matching packages together in a trusted directory. Open **Updates → Update settings → Browse**, select the directory and choose **Save & check**. **Get update** opens the folder or the HTTPS download in your browser. Custom sources never run installers automatically. Clear the field and choose **Save & check** to disable the source.

## Features introduced in 2.11

The sidebar groups pages into **Workspace**, **Insights** and **System**. Use the project switcher under the QuantumOps logo to switch Expo projects. The active page is highlighted in teal. Notifications shows the unread count, Downloads shows the number of active and queued transfers, and the footer shows the connection state and version. Hover over an icon for its label or shortcut.

- Click the QuantumOps logo or use **Ctrl+B** to toggle sidebar labels. The app remembers the choice on this device. Below 1200 logical pixels wide, the sidebar switches to icons. Open the drawer to see labels. Pick a page, press Escape or click outside to close it. Widening the window restores your preference.
- **Favorites** has independent search, platform and environment filters. Build actions and stars are shared with Builds. A refresh fetches older favorites online. Offline, saved favorites with available metadata remain browsable. Switching projects resets the Favorites filters. To start Expo on Favorites, select it in **Settings → Open with Expo**.
- Click **Quick search** or press **Ctrl+K** to find pages and actions. Type a few words, use the arrow keys to select a result and press Enter to run it. Escape dismisses the palette. Actions include switching projects, finding or refreshing builds, applying saved filters, opening comparison when two builds are available, toggling the sidebar and opening startup settings.
- Use Command in place of Ctrl on macOS. Existing shortcuts still work. **Ctrl+8** opens Favorites and **Ctrl+9** opens About. **Ctrl+F** focuses the Favorites search on that page and the Builds search elsewhere in Expo.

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

Open **Analytics** or press **Ctrl+6** (**Command+6** on macOS). Select 7, 30 or 90 local calendar days, including the day of the latest refresh. Platform and environment filters on this page are independent of Builds. Analytics is also available as the Expo opening page in Settings.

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
- **Offline browsing** · Opt in under **Settings → Startup & offline**. Up to 100 loaded builds are saved in `catalog.json` in the local QuantumOps folder. This excludes the token, signed archive URLs, commit messages and author names. A saved Expo credential and a successful online load are required first. If Expo is unreachable when you open it, the app shows the saved time and disables downloads and paging until a successful refresh. A rejected login does not open the cache. Turning off the option or forgetting the token clears the catalog.
- **Keyboard shortcuts** · Use Ctrl on Windows and Linux, or Command on macOS. Press the modifier with F to search, R to refresh, D for Downloads, comma for Settings, K for Quick search, B to toggle the sidebar, 0 for Home, or 1–9 for Dashboard, Builds, Downloads, Notifications, Settings, Analytics, Costs, Favorites and About respectively. F5 refreshes and Escape closes a dialog.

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

QuantumOps opens **Home** even with a saved Expo token. The sidebar keeps Home and Quick search at the top and the System pages at the bottom. The project selector, Expo and Insights groups appear only inside Expo. Select **Home** or press **Ctrl+0** (**Command+0** on macOS) to return to the toolbox. Search by tool name or purpose and press Enter to open the first match. Pin tools to keep them at the top across restarts. Tool pins are separate from favorite Expo builds.

**Timestamp converter** works offline without an account. Choose seconds or milliseconds and enter a Unix timestamp to see UTC and local time. Select **Use current time** for a fresh value.

## Service Monitor

Open **Home → Service Monitor** without an Expo account. Enter a name and a read-only HTTP or HTTPS health URL for a service you manage, then choose **Add service**. Use a path without secrets. The app rejects embedded credentials, query strings and fragments.

- Expand **Group and check settings** before adding a service, or select **Check settings** on a saved service. Enter a group such as Production or Staging, up to 32 characters. Names differing only in case share a group. Leave the field empty for **Ungrouped**.
- Filter by group and status, or search by name or URL. The top counts cover all services. Group counts reflect the visible rows. Filtering leaves checks and alerts running.
- QuantumOps sends a GET immediately and on launch. Choose a 1, 5 (default) or 15 minute interval. **Check** refreshes one service. **Check now** refreshes all active services, including hidden rows. Up to four checks run at once across 32 services.
- A 2xx response counts as successful. **Slow at** defaults to 1,000 ms and must be positive and shorter than the timeout (1–60 seconds, default 10). The app measures time to response headers and never follows redirects. Other status codes, failed connections and timeouts count as **Down**. Changes to response thresholds apply to new requests. Earlier readings keep their classification.
- The chart shows up to 60 checks, newest on the right. Hover for details or open **History** for a list. The percentage measures successful checks, including manual checks. Gaps while the app is closed or the service is paused are excluded.
- Choose **Rename** on a service, edit its name (up to 48 characters) and select **Save name**. The URL, history and pause state stay the same. Checks already in progress continue, and future alerts use the new name.
- Turn on **Desktop alerts** and set **Failures before alert** from 1 to 10 (default 1). The first failure shows **Down** immediately. Consecutive failed checks, including manual ones, trigger one alert at the threshold. A successful check resets the count. Recovery alerts follow an announced outage and show time since the first observed failure, which can include gaps between checks. Certificate warnings within 14 days of expiry are independent of the failure count.
- Alerts can show service and group names. Keep secrets out of both fields. **Keep running on close** shares the app’s background preference. Quit QuantumOps to stop all checks.
- **Pause** stops checks for a service until you resume it. **Remove** asks for confirmation before deleting its local history and configuration. Names, URLs, monitor preferences and readings are stored in `service-monitor.json` in the local QuantumOps folder, separate from Expo data and settings backups.

## Connect to Expo

On Home, choose **Open** next to **Expo** to use a saved token or sign in. Only the optional **Start in the tray at login** mode connects automatically for background refresh. Use **Back to Home** to leave sign-in and clear the token field.

1. Select **Get a token** to open [Expo access tokens](https://expo.dev/settings/access-tokens) in your browser. Use your own account. Limit access to the appropriate Expo account and the lowest role that allows build listing and downloads. See [Expo's token guidance](https://docs.expo.dev/accounts/programmatic-access/).
2. Paste the token into the masked field and select **Connect to Expo**. QuantumOps verifies access to the project's first page of builds before remembering the token. The app reuses that page to populate the dashboard.
3. Subsequent launches use Windows Credential Manager, macOS Keychain or Linux Secret Service under your OS account. Linux needs libsecret-1.so.0 and an unlocked Secret Service provider such as GNOME Keyring. If saving fails, a banner explains that the new token is temporary. No plaintext fallback is used.
4. **Settings → Forget token** removes the local credential, recent project list and offline catalogs, then closes the app. Finish or cancel active downloads first. This leaves downloaded files, history and favorites intact. On startup you can also retry, forget or replace an invalid saved token. To revoke a token on Expo, use the Expo access tokens page.

Desktop authentication uses the app's connection screen and OS credential store. Only the Expo GraphQL endpoint receives the bearer token. The archive request uses a separate HTTP client. Links and QR codes use the Expo build page.

## Installers

The packaging scripts write to `dist/` by default. Use `-OutputDirectory dist/3.6.6` with both scripts to keep this release separate. Each package contains the desktop client and its .NET runtime. The separate desktop launch instructions below are for development.

| Target | Package | Install location |
| --- | --- | --- |
| Windows x64 | QuantumOps-3.6.6-win-x64.msi | Program Files with a Start menu shortcut |
| Linux x64 | QuantumOps-3.6.6-linux-x64.tar.gz | Extract and run `./QuantumOps/QuantumOps` |
| macOS 15+ on Apple silicon | QuantumOps-3.6.6-osx-arm64.pkg | /Applications/QuantumOps.app |
| macOS 15+ on Intel | QuantumOps-3.6.6-osx-x64.pkg | /Applications/QuantumOps.app |

Quit QuantumOps before upgrading. An interactive Windows MSI or macOS Installer session opens QuantumOps for the signed-in user after installation. Silent deployments and Windows maintenance operations skip launch. Use `QOPS_NO_LAUNCH=1` with msiexec to suppress it during an interactive install. Linux users launch the extracted executable manually.

These packages are for evaluation. The MSI lacks an Authenticode signature. The Mac app bundles have local ad hoc signatures. The PKGs lack Developer ID signing and notarization. OS trust checks may block them. See [packaging and release checks](packaging/README.md) before distributing.

## Settings and diagnostics

1. Choose **Settings** to change appearance immediately. System follows the OS. Light and Dark override it. After connecting, Dashboard opens by default. Use **Open with Expo** to choose which page opens when you select Expo. These selections are saved automatically.
2. **Run diagnostics** checks Expo build access and latency. **Copy report** excludes URLs, file paths, raw exception messages, project names, credentials and commit text.
3. Appearance and startup page are stored under QuantumOps/settings.json in the current user's local application data folder. Notification and download preferences remain on their respective screens, linked from Settings. Existing favorites and history are preserved.

## Desktop

After publishing for Windows x64 with the command below, launch `dist/windows-portable/QuantumOps.exe`. Keep the files in that directory together. For Linux, extract the release archive and run the QuantumOps executable in its extracted directory.

With the .NET 10 SDK, run from source or publish a self-contained Windows build. For Linux or macOS, change the runtime to linux-x64, osx-arm64 or osx-x64 and choose a matching output folder.

```sh
dotnet run --project src/BuildFinch
dotnet publish src/BuildFinch -r win-x64 -c Release --self-contained -o dist/windows-portable
```

Search and filters apply to loaded rows. Load older builds adds another 20. Refresh returns to the newest page. Copy link copies an Expo build page subject to Expo access settings. Download saves an archive directly from Expo using a temporary file in the chosen folder.

### Dashboard and notifications

New Expo connections open on Dashboard and refresh every five minutes. Existing saved choices take precedence.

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
- At download time the client requests fresh metadata and checks project, build ID, expiration, status, file type and archive host. It checks nonempty content, length when reported, and SHA-256 of the received bytes against a separate read of the temporary file before moving it into place. History retains the digest for later verification.
- Verification checks transfer and disk integrity. It cannot authenticate the publisher or detect an already corrupted upstream file without an independent reference digest.

## Tests

Run `dotnet test` from the repository root, then `dotnet run --project tests/Transfer`. See the [testing guide](docs/TESTING.md) for SDK options, coverage, Windows tray tests and optional live downloads.
