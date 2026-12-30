# BuildFinch release history

See [GitHub Releases](https://github.com/michealmueller/BuildFinch/releases) for available packages. Read the [user guide](wiki/Home.md) for current instructions.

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
