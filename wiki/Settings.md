# Settings and notifications

## Personalize the workspace

Open **Settings → Appearance**. Choose Dark for the mint theme, Light for a bright workspace or System to follow the desktop. **Open with Expo** controls the page that appears when you open Expo. Expo opens automatically on launch. Enable **Show Home page** to open the toolbox before connecting.

Under **Builds layout**, choose **Classic** for the full table or [Workbench](Expo-Build-Manager.md) to view a build and its logs side by side. Open **Builds** to see the change.

**Interface scale** defaults to 90% for both Classic and Workbench. Choose a size from 75% to 125%. The window controls keep their normal size. Choose **Compact** (default) or **Comfortable** under **Interface density** to adjust spacing.

**Reset appearance** restores System theme, Frameless, Classic, 90% scale, Compact density and an expanded sidebar where space allows. Your startup choices stay unchanged. Window size, position and maximized state are saved locally outside settings backups.

**Window style** defaults to **Frameless** in both Classic and Workbench. Drag the empty space in the title bar to move the window, or double-click it to maximize or restore. The close button follows your background activity preference. Choose **System** to restore the desktop’s standard window frame immediately. Changing the window style leaves your theme and Builds layout unchanged.

![Settings showing appearance, startup, background activity and diagnostics](images/Settings.png)

**Startup & offline** lets you opt into caching build metadata. Offline browsing can show older information. Reconnect and refresh before downloading. When exporting settings, keep the file private and review what the export includes. Back up downloaded artifacts separately.

## Review activity and errors

Open **Settings → Logs & Diagnostics**. Search by message, version or date, choose a severity, and use **Refresh logs** for new events. **Copy logs** and **Export logs** include all matching events across pages. The viewer shows up to 4,096 recent events in UTC. Select **Privacy Center → Clear diagnostic logs** to remove local events and installer traces.

![Logs and Diagnostics showing a search field, severity filter, recent events and export controls](images/Logs.png)

Routine automatic build refreshes stay out of the log. You can still see manual loads, failures and the first successful load after a connection problem.

[Diagnostic sharing](Privacy-and-Security.md) is on by default in builds configured for Better Stack. Choose **Turn off sharing** in the startup notice or uncheck **Settings → Share diagnostics with BuildFinch**. This stops uploads and keeps local logs available.

On Windows, **Open log folder** opens the private files for troubleshooting. Verbose installer traces can include local paths and account names. Never attach them to a public issue.

## Decide what keeps running

With **Keep running when I close the window** enabled, closing the window can leave refresh and monitoring active. Open the tray menu to restore the window or quit completely. On Windows, check the hidden icon area if the icon is missing.

## Tune notifications

![Notifications with build activity, automatic refresh, event types and environments](images/Notifications.png)

Open **Notifications** to set the refresh interval, events and environments. Use **Test pop-up** to check desktop alerts. Turning off pop-ups still lets selected events appear in the app.

The first refresh establishes a baseline. Opening Notifications marks events read. Clear the list to remove recent entries. [Service Monitor](Service-Monitor.md) has separate alert controls.
