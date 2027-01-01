# BuildFinch release history

See [GitHub Releases](https://github.com/michealmueller/BuildFinch/releases) for available packages. Read the [user guide](wiki/Home.md) for current instructions.

## 3.10.14 Service alerts and download history

- Muting alerts during a service check no longer prevents a later alert for an ongoing outage. Service history still expires on schedule when monitoring is paused and you remove the last domain watch.
- Domain watches keep save errors visible even if a later save succeeds during the same check.
- Downloads shows when you last checked a file and clears the old checksum result when you replace it. If multiple projects save to the same path, only the latest successful download shows “Saved locally”.

## 3.10.13 Flatpak desktop integration

- Fixed a startup crash on Linux desktops with a system tray. The Flatpak tray menu can reconnect when the desktop restarts its tray service.
- Flatpak sign-in explains when the desktop Secret portal is unavailable. You can still connect for the current session.
- Linux packages share a desktop entry and square icon. The Flatpak catalog includes screenshots and a content rating.

## 3.10.12 Linux AppImage updates

- The Linux download is now `BuildFinch-3.10.12-x86_64.AppImage`. It includes a PNG icon and AppStream metadata for desktop catalogs.
- Download this version manually if you use the 3.10.11 AppImage. External tools such as AppImageUpdate can discover future releases through GitHub. The matching `.zsync` file is included in the signed checksum list.

## 3.10.11 Package inspection and signed checksums

- Open **Tools → Artifact inspector** to inspect and compare APK, AAB and IPA files locally. Check declared permissions, versions, supported architectures and package sizes.
- Use **Tools → File verification** to calculate SHA-256 and verify checksum lists or detached ECDSA signatures offline.
- The [Linux packages and SBOM workflow](https://github.com/michealmueller/BuildFinch/actions/workflows/portable.yml) produces AppImage and Flatpak builds for x64 Linux and a downloadable CycloneDX inventory for all four desktop targets. All three are permanent GitHub release assets covered by the signed checksum list.

- Manual downloads now include `SHA256SUMS.txt.sig`. Use the [signing guide](https://michealmueller.github.io/BuildFinch/signing/) to verify the checksum list before checking your standalone installer.
- In-app updates continue to verify the signed manifest. Windows and macOS installer signing status is unchanged.

## 3.10.10 Build details and QR zoom

- Details + QR now shows the build configuration beside the QR code. Expand Timing or Source & build ID to see durations, the commit message and the full build ID.
- Select the QR code to enlarge it. Select it again or press Escape to return with your sections still open.

## 3.10.9 Faster release builds

- BuildFinch now builds the Windows, macOS and Linux packages in parallel. Both Mac architectures have separate build folders.
- All four packages must pass verification before the update manifest is signed. Installation and update steps stay the same.

## 3.10.8 Quieter refresh logs

- Routine automatic build refreshes no longer add a line to Logs & Diagnostics or exported logs. Manual loads, failures and recoveries remain visible.
- When sharing is on, BuildFinch includes a count of successful automatic refreshes with the next regular batch of events. Clearing diagnostic logs or turning off sharing discards the unsent count.

## 3.10.7 Windows installer dialogs and diagnostics

- Windows Setup now includes the standard error and files-in-use dialogs to address error 2803 during upgrades.
- Search and export recent events in **Settings → Logs & Diagnostics** or remove them in Privacy Center. App-launched Windows upgrades and rollbacks keep separate private installer traces.
- Builds configured for Better Stack share new, predefined activity and error events by default. Choose **Turn off sharing** in the startup notice or uncheck **Share diagnostics with BuildFinch** in Settings. Session-only mode disables sharing and disk logging.

## 3.10.6 About BuildFinch

- The About page explains how BuildFinch helps you manage Expo builds and links directly to the source code on GitHub. Buttons wrap to fit narrower windows.

## 3.10.5 Expo-first workspace

- Expo opens automatically and uses your saved connection when available. Standalone utilities remain available under **Tools**. Enable **Show Home page** in Settings to start with the toolbox.
- Classic and Workbench default to 90% scale and Compact density. Adjust the scale from 75% to 125%, choose Comfortable spacing or reset appearance in Settings.
- Use Ctrl (Command on macOS) with plus, minus or the mouse wheel to zoom. Use Ctrl+0 to reset to 90% and Ctrl+Shift+0 to open Tools or Home.
- BuildFinch remembers window size, position and maximized state locally.

## 3.10.4 Frameless window

- Classic and Workbench now default to a frameless window with Quick search and window controls in the title bar. The close button follows your background activity preference.
- Choose **System** under **Settings > Window style** to restore the standard desktop frame. BuildFinch saves this choice independently of your theme and layout and includes it in settings backups.
- Removed retired release references from About and clarified upgrade and rollback guidance.

## 3.10.3 Workbench

- Choose **Workbench** under **Settings > Preferences > Builds layout** to inspect builds, logs and artifacts side by side. Classic remains the default.
- Filter logs by recognized Expo stages and copy the first visible error. BuildFinch remembers your layout across restarts and includes it in settings backups.
- Standalone installations on 3.10.2 can update in the app.

## 3.10.2 Fresh installation

- BuildFinch now uses its own executable, installation folder, local profile and credential store entry. Reports, installers and the copyright notice use the BuildFinch name.
- Upgrading from an incompatible installation requires a [fresh install](wiki/Installation.md). Earlier profiles and credentials stay separate.
- The Linux updater now accepts the DnsClient license included in the archive.
