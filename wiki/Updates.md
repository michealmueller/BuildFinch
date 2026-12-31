# Updates

For the Microsoft Store edition, check for updates in the Store library. For AppImage and Flatpak, verify the new download, then replace the AppImage or install the new Flatpak bundle. In-app updates and rollback are available for the MSI, PKGs and Linux tar.gz.

## Standalone updates

Use **Updates** in 3.10.2 through 3.10.10 to get 3.10.11. For a fresh installation, choose your platform on [Downloads](https://michealmueller.github.io/BuildFinch/downloads/). Reconnect to Expo in the new profile.

Open **Updates** to review the installed version and available release.

![Standalone Updates page with schedule, security, history and rollback controls](images/Updates.png)

## Update safely

1. Choose **Check for updates**. Read the release notes before installing.
2. Open **Update settings** to adjust checks and automatic downloads. Even when a package downloads automatically, installation needs your approval.
3. Review **Update security**. The updater verifies the signed GitHub manifest and checks the package size and SHA-256 checksum. Publisher signing is a separate check. **Require a trusted publisher** blocks unsigned Windows and macOS installers, including rollback packages.
4. Finish active downloads before installing. Reopen the app and confirm the version in **About**.

See the [code signing policy](https://michealmueller.github.io/BuildFinch/signing/) for package status. Manual downloads require separate verification.

## Return to the previous version

Rollback is available only when the previous release is 3.10.2 or later. Check **Update history** before using **Roll back to a previous version**. Save your work first. Rollback closes BuildFinch and may require installer prompts. The previous release may lack fixes. After rollback, automatic checks skip the version you left. A manual check can offer it again.
