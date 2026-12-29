# Installation

Install BuildFinch 3.10.2 as a new app. If you used standalone 3.10.1, reconnect to Expo. Your previous profile and credentials stay separate. Microsoft Store installations update through the Store.

[Download BuildFinch](https://michealmueller.github.io/BuildFinch/downloads/) for your system. The standalone packages include the .NET runtime. Before upgrading, finish downloads and quit the running app from the tray.

## Choose a package

- **Windows x64** — Run the MSI and open BuildFinch from Start. The unsigned MSIX in GitHub Releases is for Microsoft Store submission. Store users install and update through the Store.
- **macOS 15 or later** — Check About This Mac. Choose the Apple silicon PKG for an Apple chip or the Intel PKG for an Intel processor. Open the installer, then start BuildFinch from Applications. The bundle path remains `/Applications/BuildFinch.app`.
- **Linux x64** — Extract the tar.gz into a directory you control. From its parent folder run `./BuildFinch/BuildFinch`. Keep the extracted directory together.

## Verify the download

Get `SHA256SUMS.txt` from the same [GitHub release](https://github.com/michealmueller/BuildFinch/releases) and follow the [platform checksum instructions](https://michealmueller.github.io/BuildFinch/signing/). Stop if the values differ. A matching checksum alone cannot establish publisher identity. If your system blocks installation, review the signing policy and your organization’s requirements.

## Uninstall

If you want to remove your saved Expo credential, use **Settings → Forget token** first. Quit the app. Use Installed apps on Windows, remove the `BuildFinch.app` bundle from Applications on macOS or remove the extracted app folder on Linux. Review [local data](Privacy-and-Security.md) separately.

Next, [open your first tool](Getting-Started.md).
