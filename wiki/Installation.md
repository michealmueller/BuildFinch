# Installation

Install BuildFinch 3.10.12 or use **Updates** in an MSI, PKG or tar.gz installation from 3.10.2 through 3.10.11. If you are moving from an incompatible installation, quit it, install manually and reconnect to Expo. Your previous profile and credentials stay separate.

[Download BuildFinch](https://michealmueller.github.io/BuildFinch/downloads/) for your system. The standalone packages include the .NET runtime. Before upgrading, finish downloads and quit the running app from the tray.

## Choose a package

- **Windows x64** — Run the MSI and open BuildFinch from Start. The unsigned MSIX on GitHub is for Partner Center submission only.
- **macOS 15 or later** — Check About This Mac. Choose the Apple silicon PKG for an Apple chip or the Intel PKG for an Intel processor. Open the installer, then start BuildFinch from Applications. The bundle path remains `/Applications/BuildFinch.app`.
- **Linux x64** — Extract the tar.gz into a directory you control. From its parent folder run `./BuildFinch/BuildFinch`. Keep the extracted directory together.
- **AppImage (Linux x64)** — On a desktop with FUSE, run `chmod +x BuildFinch-3.10.12-x86_64.AppImage` and launch the file.
- **Flatpak (Linux x64)** — Run `flatpak install --user ./BuildFinch-3.10.12-linux-x64.flatpak`, then `flatpak run org.buildfinch.desktop`.

## Verify the download

Get `SHA256SUMS.txt` and its signature `SHA256SUMS.txt.sig` (starting with 3.10.11) from the same [GitHub release](https://github.com/michealmueller/BuildFinch/releases) and follow the [platform checksum instructions](https://michealmueller.github.io/BuildFinch/signing/). Stop if the values differ. A matching checksum alone cannot establish publisher identity. If your system blocks installation, review the signing policy and your organization’s requirements.

## Uninstall

If you want to remove your saved Expo credential, use **Settings → Forget token** first. Quit the app. Use Installed apps on Windows, remove the `BuildFinch.app` bundle from Applications on macOS or remove the extracted app folder or AppImage on Linux. For Flatpak use `flatpak uninstall --user org.buildfinch.desktop`. Review [local data](Privacy-and-Security.md) separately.

Next, [open your first tool](Getting-Started.md).
