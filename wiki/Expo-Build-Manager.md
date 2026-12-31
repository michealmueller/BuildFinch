# Expo build manager

Start on **Dashboard** for recent failures and available packages. Its totals cover all loaded builds, even if you have filtered the Builds page.

![Builds table with Android and iOS packages and a failed build](images/Builds.png)

## Choose a Builds layout

**Classic** shows the build table above. To investigate a failure without leaving the list, choose **Settings → Builds layout → Workbench**, then open **Builds**. Select a build on the left and choose **Logs** on the right. Select a stage to narrow the results or turn on **Errors only**.

![Workbench showing the selected Android build, log stages and a failed Gradle task](images/Workbench.png)

## Build automation

Set a default folder in Downloads, then choose **Automation** on the same page. Enable the project rule and choose a platform and environment. New completions detected on refresh are queued without overwriting files. Startup, offline recovery, older pages and session-only mode do not trigger downloads. Changing folders pauses the rule until saved again. In Notifications, use the Automatic download completed rule for targeted alerts. Retention is optional. Select 7, 30 or 90 days and save to review older automatic files still in the download history for this project. Confirm each removal individually. Clearing history or locating a moved file removes eligibility.

## Build logs

Choose Details + QR → Build logs to fetch logs on demand. Search and filter errors, then export the matching lines as text. The preview shows the last 150 matches. The viewer limits downloads to eight files, 8 MiB total and the last 20,000 readable lines within that limit. For partial logs, open the full build in Expo. Common secret patterns and URLs are hidden, but review the export before sharing. Logs may contain private data. Unavailable, unsupported or expired sources can be reviewed on the Expo build page.

## Failure diagnostics

Open a failed build to see suggested checks based on its Expo error code. Open Build logs to use additional evidence from visible log messages. Suggestions are local and advisory. Recurrence counts use distinct loaded failed builds on the same platform and exact profile with the same Expo error code.

## Build controls

Use Details + QR to cancel an active build or retry a failed build. BuildFinch checks the active project and current status again before sending a single request. Expo permissions and retained source determine availability. Confirm the result on Expo before repeating any interrupted action.

## Multi-project dashboard

On Dashboard choose Watch projects. Select up to five accessible projects and start watching. Each refresh reads the latest 20 builds per project without switching your active project or starting automatic downloads in watched projects. The first snapshot is silent. For builds that move outside the latest 20 while pending, each refresh checks up to four additional build IDs per watched project. Recent changes use your notification filters and desktop alert preference. The active project uses its regular alerts. Use Refresh watched for a manual update. Stop watching clears the session list and its activity.

## Find a release

1. Open **Builds**. Filter by platform, environment, status and format. For a device install, choose **All formats → Installable**.
2. Search for the version or build number. If it is missing, clear filters and load older builds.
3. Check the build profile. Production and production-apk both appear under Production. A shared channel alone does not determine the environment.
4. Choose **Download** to [save and verify the artifact](Downloads.md).

## Compare or share

Choose **Compare builds** and select two loaded builds. Hide matching fields to focus on changes. Reopen the comparison after a refresh to see new data. To compare two files already on your computer, use the [Artifact inspector](Developer-Tools.md).

### Share a build with a phone

Open **Details + QR** and confirm the version, build number and profile. Expand **Timing** for build durations or **Source & build ID** for commit details and the full ID.

![Android preview build 84 with its configuration, collapsed detail sections and QR code](images/Details.png)

Select the QR code to enlarge it for scanning. Select it again or press **Escape** to return to the same build.

![Enlarged QR code for the fictional preview build with a Back to details button](images/QrZoom.png)

**Details + QR** and **Copy link** share the Expo build page. The recipient may need Expo access. The link can reveal project identifiers, so share it only with authorized people.

## Keep track of a build

Select the star next to the platform. **Favorites** has its own filters. Clearing a star leaves the Expo build intact. A favorite can still expire, so save any artifact you need before its expiration date.

![Favorites showing three starred builds and search controls](images/Favorites.png)
