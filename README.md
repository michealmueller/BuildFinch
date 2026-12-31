# BuildFinch

[![Latest Release](https://img.shields.io/github/v/release/michealmueller/BuildFinch?label=Latest%20Release)](https://github.com/michealmueller/BuildFinch/releases/latest)
[![Build Installers](https://github.com/michealmueller/BuildFinch/actions/workflows/installers.yml/badge.svg?branch=main)](https://github.com/michealmueller/BuildFinch/actions/workflows/installers.yml)
[![MIT License](https://img.shields.io/github/license/michealmueller/BuildFinch)](https://github.com/michealmueller/BuildFinch/blob/main/LICENSE)

**Manage your Expo builds from your desktop.** BuildFinch is a free, open-source app for React Native developers using Expo Application Services (EAS) on Windows, macOS and Linux.

**[Download BuildFinch](https://michealmueller.github.io/BuildFinch/downloads/)** · [Watch the 60-second demo](https://michealmueller.github.io/BuildFinch/#demo) · [Take the interactive tour](https://michealmueller.github.io/BuildFinch/#features) · [Installation and signing](https://michealmueller.github.io/BuildFinch/signing/) · [Privacy](https://michealmueller.github.io/BuildFinch/privacy/)

[![Watch the 60-second BuildFinch demo showing the Expo build dashboard](pages/assets/demo-poster.webp)](https://michealmueller.github.io/BuildFinch/#demo)

## Why use BuildFinch?

- **Follow up to five projects.** Watch for new Android and iOS builds and get desktop notifications.
- **Investigate failures.** Filter build logs for errors and compare a failed build with a successful one.
- **Choose a Builds layout.** In **Settings → Preferences → Builds layout**, choose **Workbench** for a side-by-side build list and inspector. Use the arrow keys in the list and open **Overview**, **Logs**, or **Artifacts** for the selected build. Choose **Classic** to return to the default table.
- **Choose your window style.** Both layouts default to Frameless. Choose **System** under **Settings > Window style** to use the standard desktop frame.
- **Save builds for testing.** [Download new builds automatically](wiki/Downloads.md) by platform and environment, or share an installable build with a QR code.
- **Track EAS costs.** [Review estimates and budgets](wiki/Insights.md) when your Expo account has usage access.

## Find your first build

1. [Install BuildFinch](wiki/Installation.md) and launch the app. Expo opens automatically.
2. Choose **Get a token** to create a personal access token in Expo. Paste it into the app and select **Connect to Expo**.
3. Choose a project you can read. Open **Builds** to download an available package or select **Details + QR → Build logs** to investigate a failure.

BuildFinch connects directly to Expo over the internet. You can browse builds without a local checkout, Expo CLI, Docker or a separate server. Treat your token like a password. The app uses your operating system’s credential store when available. To keep the token in memory, enable [session-only mode](wiki/Privacy-and-Security.md#session-mode-and-retention) and restart before connecting. Automatic downloads are disabled in this mode.

Classic and Workbench start at **90%** scale with **Compact** density. Adjust both in [Settings](wiki/Settings.md). Use **Tools** for standalone utilities, or enable **Show Home page** to start there instead.

[Connection guide](wiki/Getting-Started.md) · [Expo build manager](wiki/Expo-Build-Manager.md) · [Troubleshooting](wiki/Troubleshooting.md) · [All guides](wiki/Home.md) · [Release history](CHANGELOG.md)

## Other tools

Open [Developer tools](wiki/Developer-Tools.md) to inspect and compare APK, AAB and IPA files or check SHA-256 and detached signatures locally. No Expo account is required.

You can also [monitor services](wiki/Service-Monitor.md), [inspect domain health](wiki/Domain-Health.md), [diagnose network problems](wiki/Network-Diagnostics.md) and [convert timestamps](wiki/Developer-Tools.md) without an Expo account.

## Diagnostics

Use [Settings → Logs & Diagnostics](wiki/Settings.md#review-activity-and-errors) to search, filter or export recent activity and errors. Builds configured for Better Stack [share new activity and error events by default](wiki/Privacy-and-Security.md#diagnostic-sharing). Choose **Turn off sharing** in the startup notice or uncheck **Share diagnostics with BuildFinch** in Settings. Raw Windows installer traces stay local.

## Install BuildFinch 3.10.13

**Updating an MSI, PKG or tar.gz installation from 3.10.2 through 3.10.12?** Open **Updates** in BuildFinch. For a fresh installation, choose the package for your platform below.

Choose a package from [Downloads](https://michealmueller.github.io/BuildFinch/downloads/). Each includes the .NET runtime. Quit the app before upgrading. Check the [signing policy](https://michealmueller.github.io/BuildFinch/signing/) before installing. The standalone Windows MSI and macOS PKGs lack publisher signatures.

| Target | Package | Install location |
| --- | --- | --- |
| Windows x64 | BuildFinch-3.10.13-win-x64.msi | Program Files with a Start menu shortcut |
| Linux x64 | BuildFinch-3.10.13-linux-x64.tar.gz | Extract and run `./BuildFinch/BuildFinch` |
| Linux x64 | BuildFinch-3.10.13-x86_64.AppImage | Make executable and run with FUSE |
| Linux x64 | BuildFinch-3.10.13-linux-x64.flatpak | Install with Flatpak |
| macOS 15+ on Apple silicon | BuildFinch-3.10.13-osx-arm64.pkg | /Applications/BuildFinch.app |
| macOS 15+ on Intel | BuildFinch-3.10.13-osx-x64.pkg | /Applications/BuildFinch.app |

For manual installs, [verify the checksum signature](https://michealmueller.github.io/BuildFinch/signing/) before comparing the package hash with `SHA256SUMS.txt`.

Use the MSI for standalone Windows installations. The unsigned MSIX is for Partner Center submission. Microsoft Store manages updates for the Store edition. See [installation](wiki/Installation.md) and [updates](wiki/Updates.md) for details.

### Linux builds and dependency inventory

From 3.10.11, [Downloads](https://michealmueller.github.io/BuildFinch/downloads/#verification) includes the AppImage, Flatpak and CycloneDX inventory (`BuildFinch-3.10.13.cdx.json`). Signed checksums cover all six desktop packages, the SBOM and the AppImage `.zsync` file. Download the latest version manually if you have the 3.10.11 AppImage. AppImageUpdate can then discover future releases. Update Flatpak manually. See [package instructions](packaging/README.md#linux-bundles-and-sbom) for verification scope and installation.

## Feedback and contributions

[Share your first experience](https://github.com/michealmueller/BuildFinch/issues/new?template=feedback.yml), [report a bug](https://github.com/michealmueller/BuildFinch/issues/new?template=bug.yml) or [request a feature](https://github.com/michealmueller/BuildFinch/issues/new?template=feature.yml). Issues are public. Leave out tokens, private project details, download links and raw logs.

See [Contributing](CONTRIBUTING.md) for code and documentation changes.

Edit [wiki/](wiki/) and submit a pull request. The [documentation workflow](docs/WIKI.md) publishes reviewed guides to GitHub Wiki and GitHub Pages.

## Support BuildFinch

BuildFinch is free and open source. If it saves you time, you can
[leave a tip on Cash App](https://cash.app/$MichealMueller420) or scan the code below.
Check that the recipient is **`$MichealMueller420`** before sending.

<a href="https://cash.app/$MichealMueller420"><img src="docs/cash-app.png" width="185" height="185" alt="Scan to tip $MichealMueller420 on Cash App"></a>

## Working with the source

Open [BuildFinch.slnx](BuildFinch.slnx) or run `dotnet build` at the repository root. Start the app with `dotnet run --project src/BuildFinch`. Use the .NET 10 SDK or see [SDK compatibility](docs/TESTING.md).

| Directory | Contents |
| --- | --- |
| [src/BuildFinch](src/BuildFinch/) | The Avalonia desktop app and its direct [Expo integration](src/BuildFinch/Expo/) |
| [tests](tests/) | Automated tests, the transfer harness and Windows tray smoke checks |
| [packaging](packaging/README.md) | Cross-platform packaging, signing and verification scripts |
| [docs](docs/) | [Roadmap](docs/ROADMAP.md), [testing guide](docs/TESTING.md) and [code signing policy](https://michealmueller.github.io/BuildFinch/signing/) |
| [pages](pages/) | [Website](https://michealmueller.github.io/BuildFinch/), privacy and code signing policies |

## License

You can use, modify and redistribute BuildFinch under the
[MIT License](LICENSE). Include the copyright and permission notices with copies
or substantial portions of the software. Third-party components retain their
own licenses. See the [contribution guidelines](CONTRIBUTING.md).
