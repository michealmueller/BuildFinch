# Updates

**Upgrading from standalone QuantumOps or BuildFinch 3.10.0?** Quit the tray app and [install BuildFinch manually](https://michealmueller.github.io/BuildFinch/downloads/) once. Older updaters cannot follow the repository move or recognize the new installer filenames. Your profile stays in place. For later releases, use **Updates**. Microsoft Store installations update through the Store.

Microsoft Store installations use Store updates. For standalone installations, open **Updates** to review the installed version and available release.

![Standalone Updates page with schedule, security, history and rollback controls](images/Updates.png)

## Update safely

1. Choose **Check for updates**. Read the release notes before installing.
2. Open **Update settings** to adjust checks and automatic downloads. Even when a package downloads automatically, installation needs your approval.
3. Review **Update security**. The updater verifies the signed GitHub manifest and checks the package size and SHA-256 checksum. Publisher signing is a separate check. **Require a trusted publisher** blocks unsigned Windows and macOS installers, including rollback packages.
4. Finish active downloads before installing. Reopen the app and confirm the version in **About**.

See the [code signing policy](https://michealmueller.github.io/BuildFinch/signing/) for package status. Manual downloads require separate verification.

## Return to the previous version

Check **Update history** before using **Roll back to a previous version**. Save your work first. Rollback closes BuildFinch and may require installer prompts. The previous release may lack fixes. After rollback, automatic checks skip the version you left. A manual check can offer it again.
