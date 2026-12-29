# BuildFinch

[![Latest Release](https://img.shields.io/github/v/release/michealmueller/BuildFinch?label=Latest%20Release)](https://github.com/michealmueller/BuildFinch/releases/latest)
[![Build Installers](https://github.com/michealmueller/BuildFinch/actions/workflows/installers.yml/badge.svg?branch=main)](https://github.com/michealmueller/BuildFinch/actions/workflows/installers.yml)
[![MIT License](https://img.shields.io/github/license/michealmueller/BuildFinch)](https://github.com/michealmueller/BuildFinch/blob/main/LICENSE)

**Manage your Expo builds from your desktop.** BuildFinch (formerly QuantumOps) is a free, open-source app for React Native developers using Expo Application Services (EAS) on Windows, macOS and Linux.

**[Download BuildFinch](https://michealmueller.github.io/BuildFinch/downloads/)** · [Watch the 60-second demo](https://michealmueller.github.io/BuildFinch/#demo) · [Take the interactive tour](https://michealmueller.github.io/BuildFinch/#features) · [Installation and signing](https://michealmueller.github.io/BuildFinch/signing/) · [Privacy](https://michealmueller.github.io/BuildFinch/privacy/)

[![Watch the 60-second BuildFinch demo showing the Expo build dashboard](pages/assets/demo-poster.webp)](https://michealmueller.github.io/BuildFinch/#demo)

## Why use BuildFinch?

- **Follow up to five projects.** Watch for new Android and iOS builds and get desktop notifications.
- **Investigate failures.** Filter build logs for errors and compare a failed build with a successful one.
- **Save builds for testing.** [Download new builds automatically](wiki/Downloads.md) by platform and environment, or share an installable build with a QR code.
- **Track EAS costs.** [Review estimates and budgets](wiki/Insights.md) when your Expo account has usage access.

## Find your first build

1. [Install BuildFinch](wiki/Installation.md) and open **Expo** from Home.
2. Choose **Get a token** to create a personal access token in Expo. Paste it into the app and select **Connect to Expo**.
3. Choose a project you can read. Open **Builds** to download an available package or select **Details + QR → Build logs** to investigate a failure.

BuildFinch connects directly to Expo over the internet. You can browse builds without a local checkout, Expo CLI, Docker or a separate server. Treat your token like a password. The app uses your operating system’s credential store when available. To keep the token in memory, enable [session-only mode](wiki/Privacy-and-Security.md#session-mode-and-retention) and restart before connecting. Automatic downloads are disabled in this mode.

[Connection guide](wiki/Getting-Started.md) · [Expo build manager](wiki/Expo-Build-Manager.md) · [Troubleshooting](wiki/Troubleshooting.md) · [All guides](wiki/Home.md) · [Release history](CHANGELOG.md)

## Other tools

You can also [monitor services](wiki/Service-Monitor.md), [inspect domain health](wiki/Domain-Health.md), [diagnose network problems](wiki/Network-Diagnostics.md) and [convert timestamps](wiki/Developer-Tools.md) without an Expo account.

## Install BuildFinch 3.10.0

**Upgrading from QuantumOps 3.9.5 or earlier?** Quit the tray app and [install BuildFinch manually](https://michealmueller.github.io/BuildFinch/downloads/) once. Older standalone versions cannot follow the repository move. BuildFinch keeps your existing profile and uses the same QuantumOps filenames. Future updates are available in **Updates**. Microsoft Store installations update through the Store.

Choose a package from [Downloads](https://michealmueller.github.io/BuildFinch/downloads/). Each includes the .NET runtime. Quit the app before upgrading. Check the [signing policy](https://michealmueller.github.io/BuildFinch/signing/) before installing. The standalone Windows MSI and macOS PKGs lack publisher signatures.

| Target | Package | Install location |
| --- | --- | --- |
| Windows x64 | QuantumOps-3.10.0-win-x64.msi | Program Files with a Start menu shortcut |
| Linux x64 | QuantumOps-3.10.0-linux-x64.tar.gz | Extract and run `./QuantumOps/QuantumOps` |
| macOS 15+ on Apple silicon | QuantumOps-3.10.0-osx-arm64.pkg | /Applications/QuantumOps.app |
| macOS 15+ on Intel | QuantumOps-3.10.0-osx-x64.pkg | /Applications/QuantumOps.app |

The unsigned MSIX is for Partner Center submission. Microsoft Store installations receive Store updates. See [installation](wiki/Installation.md) and [updates](wiki/Updates.md) for details.

## Feedback and contributions

[Share your first experience](https://github.com/michealmueller/BuildFinch/issues/new?template=feedback.yml), [report a bug](https://github.com/michealmueller/BuildFinch/issues/new?template=bug.yml) or [request a feature](https://github.com/michealmueller/BuildFinch/issues/new?template=feature.yml). Issues are public. Leave out tokens, private project details, download links and raw logs.

See [Contributing](CONTRIBUTING.md) for code and documentation changes.

Edit [wiki/](wiki/) and submit a pull request. The [documentation workflow](docs/WIKI.md) publishes reviewed guides to GitHub Wiki and GitHub Pages.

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

Starting with 3.3.2, you can use, modify and redistribute BuildFinch under the
[MIT License](LICENSE). Include the copyright and permission notices with copies
or substantial portions of the software. Third-party components retain their
own licenses. See the [contribution guidelines](CONTRIBUTING.md).
