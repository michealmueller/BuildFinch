# QuantumOps

[![Latest Release](https://img.shields.io/github/v/release/michealmueller/qops?label=Latest%20Release)](https://github.com/michealmueller/qops/releases/latest)
[![Build Installers](https://github.com/michealmueller/qops/actions/workflows/installers.yml/badge.svg?branch=main)](https://github.com/michealmueller/qops/actions/workflows/installers.yml)
[![MIT License](https://img.shields.io/github/license/michealmueller/qops)](https://github.com/michealmueller/qops/blob/main/LICENSE)

[Website](https://michealmueller.github.io/qops/) · [Downloads](https://michealmueller.github.io/qops/downloads/) · [Privacy policy](https://michealmueller.github.io/qops/privacy/) · [Code signing policy](https://michealmueller.github.io/qops/signing/)

QuantumOps is a desktop toolbox with local utilities and direct access to your Expo projects on Windows, macOS and Linux. Connect with a personal Expo token to find the projects you can access. Browsing builds requires no separate QuantumOps server, Docker, Expo CLI or local project checkout. First connection and project switching require internet access and permission to read the chosen project.

## Start here

[User guide](wiki/Home.md) · [GitHub Wiki](https://github.com/michealmueller/qops/wiki) · [Troubleshooting](wiki/Troubleshooting.md) · [Release history](CHANGELOG.md)

- [Connect to Expo](wiki/Getting-Started.md) to compare builds, share QR codes, track downloads and review costs.
- [Track Expo builds](wiki/Expo-Build-Manager.md) from Dashboard, watch multiple projects, inspect logs and diagnose failures. New builds require a trusted local project, Node and a separately signed-in global EAS CLI. Cancel and retry use Expo permissions.
- [Open Release Center](wiki/Expo-Build-Manager.md) to review Android and iOS builds, track QA, prepare store notes and automate downloads.
- [Inspect domain health](wiki/Domain-Health.md) with nested SPF analysis, inherited DMARC policies, DKIM key checks, TLS and optional IP reputation checks.
- [Check a connection](wiki/Network-Diagnostics.md) using DNS, proxy and HTTPS results.
- [Monitor services](wiki/Service-Monitor.md) to check response times, outages and certificate expiry.
- [Convert Unix timestamps](wiki/Developer-Tools.md) locally without an account.

![QuantumOps Home with Expo, Service Monitor, Network Diagnostics and Timestamp converter](wiki/images/Home.png)

## Install QuantumOps 3.9.4

Choose a package from [Downloads](https://michealmueller.github.io/qops/downloads/). Each includes the .NET runtime. Quit the app before upgrading. Check the [signing policy](https://michealmueller.github.io/qops/signing/) before installing. The standalone Windows MSI and macOS PKGs lack publisher signatures.

| Target | Package | Install location |
| --- | --- | --- |
| Windows x64 | QuantumOps-3.9.4-win-x64.msi | Program Files with a Start menu shortcut |
| Linux x64 | QuantumOps-3.9.4-linux-x64.tar.gz | Extract and run `./QuantumOps/QuantumOps` |
| macOS 15+ on Apple silicon | QuantumOps-3.9.4-osx-arm64.pkg | /Applications/QuantumOps.app |
| macOS 15+ on Intel | QuantumOps-3.9.4-osx-x64.pkg | /Applications/QuantumOps.app |

The unsigned MSIX is for Partner Center submission. Microsoft Store installations receive Store updates. See [installation](wiki/Installation.md) and [updates](wiki/Updates.md) for details.

## Contributing to the guides

Edit [wiki/](wiki/) and submit a pull request. The [documentation workflow](docs/WIKI.md) publishes reviewed guides to GitHub Wiki and GitHub Pages.

## Working with the source

Open [QuantumOps.slnx](QuantumOps.slnx) or run `dotnet build` at the repository root. Start the app with `dotnet run --project src/QuantumOps`. Use the .NET 10 SDK or see [SDK compatibility](docs/TESTING.md).

| Directory | Contents |
| --- | --- |
| [src/QuantumOps](src/QuantumOps/) | The Avalonia desktop app and its direct [Expo integration](src/QuantumOps/Expo/) |
| [tests](tests/) | Automated tests, the transfer harness and Windows tray smoke checks |
| [packaging](packaging/README.md) | Cross-platform packaging, signing and verification scripts |
| [docs](docs/) | [Roadmap](docs/ROADMAP.md), [testing guide](docs/TESTING.md) and [code signing policy](https://michealmueller.github.io/qops/signing/) |
| [pages](pages/) | [Website](https://michealmueller.github.io/qops/), privacy and code signing policies |

## License

Starting with 3.3.2, you can use, modify and redistribute QuantumOps under the
[MIT License](LICENSE). Include the copyright and permission notices with copies
or substantial portions of the software. Third-party components retain their
own licenses. See the [contribution guidelines](CONTRIBUTING.md).
