# BuildFinch release history

See [GitHub Releases](https://github.com/michealmueller/BuildFinch/releases) for available packages. Read the [user guide](wiki/Home.md) for current instructions.

## 3.10.3 Workbench

- Choose **Workbench** under **Settings > Preferences > Builds layout** to inspect builds, logs and artifacts side by side. Classic remains the default.
- Filter logs by recognized Expo stages and copy the first visible error. BuildFinch remembers your layout across restarts and includes it in settings backups.
- Standalone installations on 3.10.2 can update in the app.

## 3.10.2 Fresh installation

- BuildFinch now uses its own executable, installation folder, local profile and credential store entry. Reports, installers and the copyright notice use the BuildFinch name.
- **Standalone users on 3.10.1** should quit the earlier app, [install 3.10.2 manually](wiki/Installation.md) and reconnect to Expo. Earlier profiles stay separate. Rollback across this change is unavailable.
- The Linux updater now accepts the DnsClient license included in the archive.

## 3.10.1 BuildFinch installers

- Windows, macOS and Linux package filenames now start with BuildFinch.
