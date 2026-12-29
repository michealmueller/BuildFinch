# BuildFinch roadmap

## 3.9.5 · Downloads and reliability

- Configure automatic downloads in Downloads. Saved project rules carry over. Distinct builds that finish between refreshes can share a creation time without missing a download.
- Follow previously seen pending builds beyond the latest 20 in watched projects. Limit the history kept in memory for completed builds.
- See clearer failure suggestions and the last 20,000 readable log lines within the download limit. Open partial logs in Expo for more context.
- Reach controls in smaller windows by scrolling. The simplified dashboard keeps build totals, watched projects, available downloads and failures.
- Build Command Center and Release Center are deferred pending adoption feedback. Starting builds through a local CLI is removed. Cancel and retry remain in build details. Existing review data stays on disk.

## 3.9.4 · Multi-project dashboard

- Watch up to five Expo projects together, review recent activity and receive cross-project alerts without switching workspaces.

## 3.9.3 · Build controls

- Cancel active builds, retry failed Android or iOS builds and start builds from a trusted local project using EAS CLI.

## 3.9.2 · Failure diagnostics

- Find likely causes of failed builds, review suggested fixes and see recurring failures across loaded builds.

## 3.9.1 · Build logs

- Search Expo build logs, highlight errors and export filtered text from the build details window.

## 3.9.0 · Build Command Center

- Follow queued and running Expo builds on Dashboard with live elapsed time, build stages and available wait estimates.

## 3.8.5 · Release Center refinements

- Choose target platforms, pin releases, search custom tags and see when automatic downloads are paused. QA checks now account for failed builds.

## 3.8.4 · Build automation

- Opt into automatic downloads by platform and environment, configure completion alerts and review older downloads before removal.

## 3.8.3 · Release assistant

- Prepare store notes and copy or export a release report with platform details, readiness and QA progress.

## 3.8.2 · Build intelligence

- See reliability, recurring Expo errors and changes in failure rate and build time for each platform and profile.

## 3.8.1 · Release checklists

- Customize QA checks, track testing status and keep release notes and private annotations for each version.

## 3.8.0 · Release Center

- Review Android and iOS builds by version and environment, spot missing or expiring packages and compare earlier releases.

## 3.7.4 · Session privacy and retention

- Enable session-only mode in Privacy Center and restart to keep your saved profile separate.
- Choose how long to retain service history and see a breakdown of storage by file type.
- Reduce background wakeups between domain checks and combine dashboard refreshes.

## 3.7.3 · Availability and printable reports

- Review weekly and monthly service availability over rolling 7-day and 30-day periods.
- Compare performance between the first and second halves of each period and export CSV, JSON or PDF.
- Save a printable redacted Domain Health report as PDF.

## 3.7.2 · Incident history

- Track ongoing and resolved outages with failure counts and observed duration.
- Review mean time to recovery and a history of maintenance settings and manual mutes.
- Save local incident notes and export a JSON report from Service Monitor.

## 3.7.1 · Scheduled domain monitoring

See the [domain monitoring privacy review](Domain-monitoring-privacy.md).

- Schedule checks hourly, every six hours or daily and keep 1, 7 or 30 days of local history.
- Compare saved checks and optionally receive desktop alerts when DNS or email policies change.
- Get certificate and optional registry expiration reminders. Clear history in Privacy Center.

## 3.7.0 · Operations dashboard

- See service health, outages, recoveries and upcoming certificate and domain expirations on Home.
- Customize dashboard widgets, open pinned tools and compare sampled uptime and response times.
- Review recent failures from loaded Expo builds and local download history.

## 3.6.12 · Domain Health advanced checks

- Compare DNS answers and cache lifetimes across the device, Cloudflare and Google.
- Check BIMI, MTA-STS and TLS-RPT records. Optionally fetch the MTA-STS policy and compare its rules with published mail servers.
- Opt in to DNSSEC results from Google Public DNS and registry expiration dates via RDAP. Redacted reports omit names and record values.

## 3.6.11 · Service Monitor history and alerts

- Start recurring HTTPS checks directly from Domain Health with Add to Service Monitor.
- Compare sampled uptime over 24 hours, 7 days and 30 days and chart mean HTTP response times in History.
- Set certificate warnings to 7, 14, 30 or 60 days and schedule daily maintenance windows while checks continue.

## 3.6.10 · Domain Health dashboard

- Review grouped DNS, email, HTTPS and IP reputation results with suggested next steps. Copy individual DNS values on demand.
- Inspect the certificate chain and common security headers on the initial HTTPS response.
- Run checks again to compare DNS records, policy findings and certificates in memory.

## 3.6.9 · Email diagnostics

- Follow SPF includes and redirects, count DNS terms across nested policies and expand macros with optional sender inputs.
- Discover inherited DMARC policies and inspect RSA and Ed25519 DKIM records.
- Exercise the native Domain Health window and redacted report export on Windows, macOS and Linux with offline fixtures.

## 3.6.8 · Domain Health and connectivity

- Inspect DNS, mail policies and TLS certificates in [Domain Health](../wiki/Domain-Health.md). Compare DNS answers with Cloudflare and Google on request.
- Check a public sending IPv4 address with PSBL and DroneBL. Verify provider access before submitting the address and preview a redacted JSON report.
- Run an on-demand connection check, review a service incident and recheck failures across hosts.
- Review and clear local histories and offline catalogs in Privacy Center.
- Retry failed transfers in bulk, locate moved files by checksum and see monitor and queue status on Home.

## 3.6.7 · Everyday improvements

- Open contextual Wiki guides with F1, search keyboard shortcuts in About and dismiss the Home release summary.
- Track sampled uptime, average response time and the next scheduled service check.
- Convert ISO dates and Unix timestamps in either direction, filter download history and copy checksums.

## 3.6.6 · Home improvements

- Open tools from the whole card, highlight hovered cards and show favorite status with pushpin icons.
- Show the search shortcut in the empty field and a clear button while filtering.

## 3.6.5 · Midnight Mint

- Refresh dark mode, the app and tray icons, and the update banner with the same mint palette.
- Add an interactive feature tour and platform-specific download suggestions to the website.

## 3.6.4 · Service Monitor

- Group services, search by name or URL and filter by status. Check one service without refreshing the others.
- Set slow response and timeout thresholds per service. Preserve existing readings and defaults across upgrades.
- Choose how many consecutive failures trigger a desktop alert. Include the group and last known success, then report recovery once.

## 3.6.3 · Test maintenance

- Replace the legacy xUnit v2 packages with xUnit v3 and keep headless Avalonia tests running under VSTest. See the [migration results](TESTING.md#xunit-v3-migration-sec-002).

## 3.6.2 · Service Monitor

- Rename services while keeping the URL, check history and pause state. Use the new name in future alerts.
- Skip queued checks when a service is paused or removed as a slot opens.

## 3.6.1 · System navigation

- Keep Home, Quick search and System navigation available across tools without Expo sign-in.
- Move update checks, downloads, preferences, history and rollback to Updates. Keep release notes and application details in About.

## 3.6.0 · Toolbox

- Launch Expo and local utilities from searchable Home cards. Pin favorite tools across sessions.
- Start on Home and show the sidebar only inside Expo. Preserve the selected opening page for Expo. Use Ctrl+0 or Command+0 for Home.
- Convert Unix timestamps offline without an Expo account.
- Monitor HTTP health, response times and TLS certificate expiry with local history, background checks and optional desktop alerts.

## 3.5.3 · Microsoft Store packaging

Build and validate a Windows x64 MSIX before creating each release draft. Attach the unsigned MSIX to GitHub Releases for manual Partner Center submission. Store installations receive updates through Microsoft Store.

## 3.5.1 · GitHub Actions builds and signing transition

Build and verify all four packages on main. Introduce the signing key for subsequent releases, using the original Windows signer for 3.5.1. Later version bumps prepare a signed draft for approval.

## 3.5.0 · Update security and recovery

- Check signing prerequisites and validate local and GitHub draft assets before publication.
- Verify installer publishers, allow strict mode and report verification results in diagnostics.
- Keep dated update history, send ready alerts and offer rollback with a verified Windows reinstall fallback.
- Exercise tampering, rejected signatures and failed recovery using isolated tests.

See [update security](../CHANGELOG.md#whats-new-in-35). Production publisher signing and Apple notarization remain separate follow-ups.

## 3.4.0 · Automatic updates

BuildFinch checks the public GitHub release feed on startup and daily or weekly.
Manual checks, release notes, reminders, skipped versions, cancellable background
downloads, SHA-256 checks, signed manifests, Update & Restart and recovery diagnostics
are covered in the [update guide](../CHANGELOG.md#whats-new-in-34).
See [release signing](../packaging/README.md#signed-github-updates) for maintainer setup.

## 3.3.x · Project discovery, distribution and licensing

Automatic project discovery, default project selection and safe filenames arrived in
3.3.0. The standalone solution and archive extension fix followed in 3.3.1.
Version 3.3.2 introduced the MIT license and interactive installer launch hooks.

## 3.2.0 · System tray and background reliability (evaluation build)

- Use a stable Windows icon ID across upgrades in the same location.
- Explain how to keep the finch icon visible on first use.
- Open Windows taskbar settings from the app.
- Check registration periodically and recover automatically after a failure.
- Re-register the icon when Windows Explorer restarts.
- Confirm the first close that would leave the app running.
- Offer taskbar minimization and keep the app reachable during tray outages.
- Include registration, last check, recoveries and close behavior in diagnostics.

See [Background activity](../CHANGELOG.md#whats-new-in-32) for the settings and platform differences.

## 3.1.0 · Permission-aware navigation

- Detect effective account permissions with the first page of builds.
- Disable unavailable pages in the sidebar and guard shortcuts, Quick search and startup navigation.
- Show the token’s effective Expo role in Settings.
- Include an access overview in diagnostics and the redacted support report.
- Recheck permissions on project changes and refreshes.
- Distinguish explicit denials from connection failures and unavailable data.
- Skip restricted usage, budget and payment queries and clear stale financial details.

See the [permissions guide](../CHANGELOG.md#whats-new-in-31) for access requirements and recovery steps.

## 3.0.0 · Application management

BuildFinch moves directly from 2.11.0 to 3.0.0. The standalone client continues to connect directly to Expo. See the [3.0 guide](../CHANGELOG.md#whats-new-in-30).

| Feature | What users can expect |
| --- | --- |
| Automatic update checks | See when a newer BuildFinch version is available and choose when to upgrade. |
| In-app changelog | Read what changed in each release from About. |
| Settings backup and restore | Export and restore preferences without copying Expo credentials. |
| Improved logging and diagnostics | Troubleshoot connection, update and download failures with a report that omits secrets. |
| Installer upgrades | Preserve local settings, favorites, history and credential access when upgrading from 2.11.0. |
| Code signing and notarization | Sign Windows releases and sign and notarize macOS releases for distribution. |

Automated checks cover local and simulated HTTPS updates, the changelog, settings backups, report redaction, profile compatibility and signing workflow behavior. Production signing, notarization and native upgrade trials require the corresponding release environments. Follow the [packaging checklist](../packaging/README.md#validation-and-release-checklist) for platform-specific upgrade and signing checks.

## 2.9.0 · Build analytics

- Explore outcomes, failure rates and build times for the active project.
- Compare 7, 30 and 90 days by platform, environment and build profile.
- Open failed builds from the report and review Expo error codes.

## 2.10.0 · Build costs and budgets (implemented)

Help teams answer two questions. How much are we spending on builds, and which projects or repeated failures are driving that spend?

### Cost breakdown

- Show current billing period, month-to-date spend, available credits and the change from the same point in the previous period.
- Break down costs by account, project, platform, build profile and worker type when the source supports that detail.
- Show total attributable spend divided by successful builds. Show failed and retried build spend separately, with links to the affected builds. Count each charge only once.
- Highlight the projects and profiles with the largest increases and allow a CSV export with currency, period, source and coverage.

### Budget alerts

- Let users set monthly account and project budgets and choose warning thresholds. Offer 80% and 100% as defaults.
- Show a month-end forecast when enough data is available. Separate forecast warnings from thresholds already reached.
- Use the existing notification history and desktop pop-ups. Deduplicate each alert by budget, billing period and threshold.

### Data quality and permissions

1. Verify what Expo exposes for each account role, plan and billing period. Evaluate a user-supplied billing export for accounts without programmatic access.
2. Show verified charges, estimates and forecasts separately. Include the currency, source, last update and any missing coverage. Never present unavailable costs as zero or infer charges from duration alone.
3. Keep account-wide costs and unallocated credits separate from per-project totals. Avoid combining different currencies. Require appropriate access before showing billing data.
4. Test partial data, missing permissions, credits, retries, canceled builds, duplicate records, no successes, calendar boundaries and alert resets.

### 2.10.0 delivery notes

The [Costs page](../CHANGELOG.md#features-introduced-in-210) uses authorized Expo usage queries. Monthly budgets use estimated pre-credit spend in UTC calendar months. Expo cycles, credit balances, estimated overage and account payment status stay separate. Confirm billed amounts in the original Expo receipt.

Expo documents [invoice and receipt downloads](https://docs.expo.dev/billing/invoices-and-receipts/) as PDFs for owners and admins. Those account documents do not provide a reliable per-build data contract. No PDF or billing CSV import is included. Revisit import if a structured export provides build IDs, currencies, credits and billing dates.

## 2.11.0 · Navigation and usability (implemented)

- A collapsible sidebar with grouped pages, vector icons, active highlights and saved preferences.
- A dedicated Favorites page with independent filters and the same build actions as Builds.
- A project switcher, unread and download badges, and connection status in the sidebar.
- A searchable command palette for pages and actions. A compact drawer keeps navigation available on narrower windows.

See the [navigation guide](../CHANGELOG.md#features-introduced-in-211) for shortcuts and responsive behavior.

## Backlog · Unscheduled

**Optional engagement metrics** could help prioritize improvements by counting tool opens and completed actions. The proposal would keep collection off by default, require opt-in and avoid persistent identifiers, project data, URLs, paths and free text. Review provider logs, retention, withdrawal of consent and privacy disclosures before deciding whether to proceed. No provider or release is selected.

**Team collaboration** remains a future option. Ideas include shared approvals, comments and testing feedback, release coordination and role-based permissions.

## Microsoft Store Submission Assistant (implemented with 3.7.0)

Use GitHub Actions to prepare future Store updates when a stable GitHub release is published. Keep the workflow free to use, with no credit card, Entra tenant, or Partner Center credentials in GitHub. This workflow change needs no app version bump.

- Reuse the exact [Windows x64 MSIX](../packaging/README.md#microsoft-store-msix) attached to the release. Verify its identity, version and SHA-256 against the Store job for the release commit. Stop on a mismatch. Skip drafts, prereleases and validation builds.
- Generate copy-ready **What's new** text and a submission checklist in the Actions summary. Link directly to the verified MSIX and the BuildFinch page in Partner Center.
- Keep submission manual. In Partner Center, select **Start update**, upload the verified MSIX, paste the release notes, review the submission and send it for certification.
