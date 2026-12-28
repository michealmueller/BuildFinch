# Expo build manager

Start on **Dashboard** for recent failures and available packages. Its totals cover all loaded builds, even if you have filtered the Builds page.

![Builds table with Android and iOS packages and a failed build](images/Builds.png)

## Release Center

Open **Release Center** in Expo. Each row uses the newest loaded attempt on each platform for that version and environment. Review the actual profiles and formats before shipping. Missing means absent from the loaded pages. Load older builds for more history. Compare uses the nearest earlier loaded version by build time on the same platform and environment. Readiness checks artifact availability, not store acceptance.

## Release checklists

Expand a version and choose **Edit review**. Add or remove checks, record testing status and save. Passing requires every check. Replacing a platform build resets checks and testing status while keeping notes. Reviews stay local to this project. Session-only reviews disappear on exit. Use Clear review twice to remove the saved entry.

## Build intelligence

In Release Center, expand a version. Reliability is the success percentage of up to ten finished or failed attempts for that platform and exact profile through the selected build. The previous ten loaded outcomes provide the comparison. The failure rate change is in percentage points. Median duration uses successful builds with positive build times. Repeated codes appear after two failures. Load older builds for more context.

## Release assistant

Expand a version in Release Center and open **Release assistant**. The store draft starts with your saved release notes or a version label. Edit it before copying. Copy or save the full text report for a timestamped platform and QA summary. The assistant omits private annotations, individual check names, links and commit messages. Review what you wrote before sharing. Exports persist in session-only mode.

## Build automation

Set a default folder in Downloads, then choose **Automation** in Release Center. Enable the project rule and choose a platform and environment. New completions detected on refresh are queued without overwriting files. Startup, offline recovery, older pages and session-only mode do not trigger downloads. Changing folders pauses the rule until saved again. In Notifications, use the Automatic download completed rule for targeted alerts. Retention is optional. Select 7, 30 or 90 days and save to review older automatic files still in the download history for this project. Confirm each removal individually. Clearing history or locating a moved file removes eligibility.

## Release Center refinements

Use the target selector to choose both platforms or just one for this project. Filter by status or pinned releases and search by version, environment or tag. Choose Apply after changing targets or filters. Edit review saves pins and comma-separated tags locally. Release tags persist across retries. Platform tags follow the current build and reset on replacement. Passing requires available builds for all targets. Automatic downloads track builds that leave the loaded page while running.

## Build Command Center

Open Dashboard to track active builds. Elapsed time starts at creation. Status and wait estimates come from the last Expo refresh. Use Notifications to set the refresh interval. Offline data freezes at the last sync. Inspect a build for details. Previously seen active builds stay tracked across pages until a terminal status arrives.

## Build logs

Choose Details + QR → Build logs to fetch logs on demand. Search and filter errors, then export the matching lines as text. The preview shows the last 150 matches. The viewer limits downloads to eight files, 8 MiB total and 20,000 lines. Common secret patterns and URLs are hidden, but review the export before sharing. Logs may contain private data. Unavailable, unsupported or expired sources can be reviewed on the Expo build page.

## Failure diagnostics

Open a failed build to see suggested checks based on its Expo error code. Open Build logs to use additional evidence from visible log messages. Suggestions are local and advisory. Recurrence counts use distinct loaded failed builds on the same platform and exact profile with the same Expo error code.

## Build controls

Use Details + QR to cancel an active build or retry a failed build. QuantumOps checks the active project and current status again before sending a single request. Expo permissions and retained source determine availability. To start a build, install Node and global eas-cli, sign in with eas login, and select Start build on Dashboard. Choose a trusted folder with eas.json and a static app.json matching the current EAS project ID. Dynamic configurations are unsupported. Choose a platform and profile, then confirm the upload. Local scripts can run and builds can incur charges. The CLI uses its own login. Confirm the result on Expo before repeating any interrupted action.

## Multi-project dashboard

On Dashboard choose Watch projects. Select up to five accessible projects and start watching. Each refresh reads the latest 20 builds per project without switching your active project or starting automatic downloads in watched projects. The first snapshot is silent. Recent changes use your notification filters and desktop alert preference. The active project uses its regular alerts. Use Refresh watched for a manual update. Stop watching clears the session list and its activity.

## Find a release

1. Open **Builds**. Filter by platform, environment, status and format. For a device install, choose **All formats → Installable**.
2. Search for the version or build number. If it is missing, clear filters and load older builds.
3. Check the build profile. Production and production-apk both appear under Production. A shared channel alone does not determine the environment.
4. Choose **Download** to [save and verify the artifact](Downloads.md).

## Compare or share

Choose **Compare builds** and select two loaded builds. Hide matching fields to focus on changes. Reopen the comparison after a refresh to see new data.

**Details + QR** and **Copy link** share the Expo build page. The recipient may need Expo access. The link can reveal project identifiers, so share it only with authorized people.

## Keep track of a build

Select the star next to the platform. **Favorites** has its own filters. Clearing a star leaves the Expo build intact. A favorite can still expire, so save any artifact you need before its expiration date.

![Favorites showing a starred build and search controls](images/Favorites.png)
