# Installation

[Download QuantumOps](https://michealmueller.github.io/qops/downloads/) for your system. The standalone packages include the .NET runtime. Before upgrading, finish downloads and quit the running app from the tray.

## Choose a package

- **Windows x64** — Run the MSI and open QuantumOps from Start. The unsigned MSIX in GitHub Releases is for Microsoft Store submission. Store users install and update through the Store.
- **macOS 15 or later** — Check About This Mac. Choose the Apple silicon PKG for an Apple chip or the Intel PKG for an Intel processor. Open the installer, then start QuantumOps from Applications.
- **Linux x64** — Extract the tar.gz into a directory you control. From its parent folder run `./QuantumOps/QuantumOps`. Keep the extracted directory together.

## Verify the download

Get `SHA256SUMS.txt` from the same [GitHub release](https://github.com/michealmueller/qops/releases) and follow the [platform checksum instructions](https://michealmueller.github.io/qops/signing/). Stop if the values differ. A matching checksum alone cannot establish publisher identity. If your system blocks installation, review the signing policy and your organization’s requirements.

## Uninstall

If you want to remove your saved Expo credential, use **Settings → Forget token** first. Quit the app. Use Installed apps on Windows, remove QuantumOps from Applications on macOS or remove the extracted app folder on Linux. Review [local data](Privacy-and-Security.md) separately.

Next, [open your first tool](Getting-Started.md).
