# Desktop packaging

Version 3.10.14 pins 3.10.13 as the previous stable release for upgrade checks and rollback. The standalone packages, app data, credential target and signed manifests use BuildFinch.

## Linux bundles and SBOM

See [Linux package testing](../docs/LINUX-TESTING.md) for the Ubuntu and WSL setup, offline .NET checks and desktop smoke tests. The AppImage uses `io.github.michealmueller.BuildFinch` for AppStream. The standalone Flatpak keeps `org.buildfinch.desktop` and its existing profile. Its launcher, MetaInfo and catalog use that same ID. Neither Linux ID is a Store identity.

The [Linux packages and SBOM workflow](https://github.com/michealmueller/BuildFinch/actions/workflows/portable.yml) runs on pull requests and main in a read-only Ubuntu job. It uses no release credentials. It also supports manual runs. Use GitHub Releases for permanent downloads. Actions retains separate validation copies for 30 days. Use a reviewed main commit for distribution. Pull request artifacts are for validation only.

- **SBOM** contains a CycloneDX JSON inventory. Syft scans the unpacked, self-contained Release publish directories for Windows x64, Linux x64 and both Mac architectures together. The inventory covers the app dependencies Syft detects before bundling. It excludes installer wrappers, the AppImage runtime, Flatpak platform and host libraries. The workflow checks the product version and representative packages.
- **AppImage** ships the Linux x64 publish with the pinned type 2 runtime. Set execute permission with `chmod +x BuildFinch-3.10.14-x86_64.AppImage`. Launch it on an X11 or XWayland desktop with FUSE support. The package includes a PNG icon and AppStream metadata. CI validates the metadata, checks the embedded GitHub update string, extracts the image, compares its files and smoke tests startup under Xvfb.
- **Flatpak** contains the same Linux publish for `org.buildfinch.desktop`. Use `flatpak install --user ./BuildFinch-3.10.14-linux-x64.flatpak` and `flatpak run org.buildfinch.desktop`. The bundle references the Freedesktop 25.08 runtime on Flathub. File chooser access depends on desktop portals. CI imports the bundle into a temporary OSTree repository and compares the application files without installing it.

From 3.10.11 the release includes these three files in the signed checksum list. Starting with 3.10.12, CI also generates `BuildFinch-3.10.14-x86_64.AppImage.zsync` from the final image, checks its headers and includes it in the signed checksums. The Linux job has no signing credentials. Replace the 3.10.11 AppImage manually once. AppImageUpdate uses the embedded GitHub release pattern to discover subsequent releases. Install new Flatpak bundles manually. The archive updater is disabled in both packages. Keep the runtime and Syft downloads pinned by version and SHA-256 when updating the scripts.

## Optional Better Stack ingestion

Official builds read the GitHub Actions variable `BETTERSTACK_INGESTING_HOST` (hostname only) and the secret `BETTERSTACK_SOURCE_TOKEN` in the standalone and Store packaging steps. Use a dedicated Better Stack HTTP log source. Anyone with a copy of the app can recover this ingestion token and submit events, so treat incoming events as untrusted. Monitor ingestion usage. Never substitute an account API key or a token used by other services. When rotating, configure the replacement before building and revoke the old token in Better Stack. Old clients cannot use the replacement until updated.

For a local Release build, both `BUILDFINCH_BETTERSTACK_HOST` and `BUILDFINCH_BETTERSTACK_SOURCE_TOKEN` must be set in the build environment to include sharing. Leave both unset for local-only builds. Never commit values or publish build logs containing credentials. Configured builds default to sharing when the profile has no saved preference. Users can opt out from the startup notice or Settings. Session-only mode always keeps events local.

In Better Stack Live tail, select the BuildFinch source. Inspect `level` for info, warning and error events, `area` for the feature and `code` for the operation. For example, `AboutOpened` indicates a screen visit and `MsiDialogMissing` indicates error 2803. Events are best effort. The client batches up to 64 in memory every ten seconds, drops failed batches and does not replay history. Events lack a user or device identifier. Do not infer unique user counts or assume adjacent events came from the same installation.

## Build on Windows

Run these commands in PowerShell 7.3+ from the project root with a .NET 10 or 11 SDK. The version comes from src/BuildFinch/BuildFinch.csproj. Bootstrapping uses a workspace-local WiX 5.0.2 tool and matching UI extension, [macospkg 0.8.0](https://github.com/deploymenttheory/go-macos-pkg/releases/tag/v0.8.0) and [rcodesign 0.29.0](https://github.com/indygreg/apple-platform-rs/releases/tag/apple-codesign%2F0.29.0). The three downloaded archives are checked against pinned SHA-256 values.

```powershell
./packaging/bootstrap.ps1
./packaging/build.ps1
./packaging/verify.ps1
```

Use `./packaging/build.ps1 -Targets win-x64` or `./packaging/build.ps1 -Targets osx-arm64,osx-x64` for individual rebuilds. Verification expects the three installers and the Linux archive. Use `./packaging/build.ps1 -Targets linux-x64` to rebuild that archive separately. The checked-in ICO and ICNS are generated by packaging/icons.ps1 from the desktop Q mark. Re-run that script only to regenerate the artwork.

To time the same four parallel builds used by Actions after bootstrapping, use a fresh validation directory.

```powershell
$ErrorActionPreference = 'Stop'
. ./packaging/Pipeline.ps1
$out = (New-Item -ItemType Directory -Path "dist/validation-$([guid]::NewGuid())").FullName
Measure-Command {
    Invoke-ParallelPackageBuild -OutputDirectory $out
    ./packaging/verify.ps1 -OutputDirectory $out
}
```

Run `./packaging/icons.ps1 -WindowsOnly` to regenerate just `src/BuildFinch/BuildFinch.ico` from the finch geometry in `Sidebar.cs`. Run without flags to regenerate the macOS icon and website SVG too. The executable, window, tray, Start menu shortcut and installed apps entry use this file.

Each run uses a fresh staging folder under packaging/bin. By default the finished packages go to dist. To test a rebuild without replacing release files, pass the same `-OutputDirectory dist/validation` to build.ps1 and verify.ps1. For an upgrade comparison, include the previous packages in that directory too. The self-contained Windows build is packaged into an x64 MSI with a stable upgrade code and advertised Start menu entry. The macOS builds use separate architecture-specific .NET single-file hosts with the native libraries beside them. Each .app bundle is ad hoc signed before macospkg creates a flat component and product package. The minimum Mac version is set to 15 for the [supported .NET 10 targets](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md).

Linux x64 ships as a self-contained tar.gz with executable permissions. The dist directory contains the installers, Linux archive and SHA256SUMS.txt. Staging and release outputs are ignored by Git. On first launch, each user connects their own Expo account with a token. Confirm a second launch reuses the OS credential, and that Settings → Forget token removes it. Verify Keychain access again after upgrades on a Mac.

## MIT license

Each package includes a copy of the root `LICENSE` named
`BuildFinch-LICENSE.txt` beside the executable on Windows and Linux and inside
`BuildFinch.app/Contents/Resources` on macOS. Keep this file with the distribution.
Verification compares the packaged bytes with the source license.

## Signature setup

The Updates card, Windows progress dialog and macOS welcome page use the same [Signature banner](../src/BuildFinch/Updates/Signature.png). Run `./packaging/icons.ps1 -SignatureOnly` on Windows to regenerate it from the desktop finch. Keep the PNG in source control. The MSI uses native progress events and asks for confirmation on cancel. Both Mac packaging paths add a versioned welcome page to the generated distribution. Linux shows update activity in the desktop app.

## Launch after installation

The Windows MSI starts the installed executable on successful completion of a full interactive install or major upgrade. Its UI action runs once and lets setup finish without waiting for the app to close. Use `msiexec /i BuildFinch-X.Y.Z-win-x64.msi BUILDFINCH_NO_LAUNCH=1` to opt out. Reduced, basic and silent modes, repairs, patches and removals skip launch.

Both Mac package workflows include `macos/postinstall`. The hook checks the target volume, command-line install flag, console owner and interactive Installer process. It opens BuildFinch in that user's session with the user's privileges. A blocked launch leaves the installation intact. Run `sh packaging/test-postinstall.sh` from the root to exercise the hook with simulated system commands. On Windows, use the shell included with Git for Windows.

Before distribution, test an interactive install and upgrade in a disposable user session on each installer platform. Confirm one window opens with the correct user profile. Confirm a silent install stays quiet. On Windows also test repair, removal and the opt-out property. The Linux archive has no install hook.

## Signing readiness and release validation

Run `./packaging/check-signing.ps1` on the Windows release machine after bootstrap.
It checks the SDK, tools, original update key and publisher configuration without
creating a key or submitting a package. Run the platform checks before signing.

- On Windows, set `BUILDFINCH_WINDOWS_THUMBPRINT` to the certificate thumbprint
  and run `./packaging/check-signing.ps1 -Target Windows`. Build with
  `-SignWindows` for timestamped signatures on the EXE, DLL and MSI.
- On the Mac, run `./packaging/check-signing.ps1 -Target Mac -ApplicationIdentity $applicationIdentity -InstallerIdentity $installerIdentity -KeychainProfile $profileName`.
  It checks both Developer ID identities and reads notarization history. Build
  the signed, notarized PKGs on that machine and copy them into staging.
  Set `BUILDFINCH_MAC_TEAM_ID` to the same ten-character team ID on the verifier.

The release scripts require publisher signatures by default. While publisher
credentials are unavailable, explicitly pass `-AllowUnsignedInstallers` to
the release readiness check, signed verification and every release check.
This permits missing OS signatures only. The release still requires valid
BuildFinch signatures on both the manifest and the checksum list. Disclose the unsigned installers in release notes.
Run `./packaging/test-security.ps1` for offline failure and recovery tests.

## Microsoft Store MSIX

Use the MSIX submission in Partner Center. The EXE/MSI download URL form
cannot accept this file. Copy the values from **Product identity** into
GitHub **Settings → Secrets and variables → Actions → Variables** for this
repository. These values are public package metadata.

| Repository variable | Partner Center value |
| --- | --- |
| `STORE_IDENTITY_NAME` | Package/Identity/Name (`MuellerTek.BuildFinch`) |
| `STORE_PUBLISHER` | Package/Identity/Publisher including `CN=` |
| `STORE_PUBLISHER_DISPLAY_NAME` | Package/Properties/PublisherDisplayName |

On every push to main, the **store** job builds a self-contained Windows x64
MSIX for Windows 10 build 19041 or later. It uses the Windows SDK to pack and
unpack the app and checks identity, version, runtime, license, icons and Store
update mode. Missing identity settings fail the job and block release drafting.
The app version is followed by a zero fourth component in the MSIX manifest.

1. Open [Build installers](https://github.com/michealmueller/BuildFinch/actions/workflows/installers.yml)
   for the release commit. The run summary shows **Microsoft Store · Windows x64**.
   Use a **Release build** from the version bump. Ordinary merges are marked
   **Validation build** because they reuse the current version.
2. Download `BuildFinch-<version>-win-x64.msix` from the matching GitHub release.
   Check its SHA-256 against the run summary with `Get-FileHash -Algorithm SHA256 <path>`.
   The Actions copy is also available for 30 days and may have an attempt
   suffix on reruns. The release filename stays the same.
3. After approving the release, create a new submission under the existing BuildFinch product in
   Partner Center. Upload the MSIX under **Packages** and review the submission
   before sending it for certification. The workflow never signs into Partner
   Center or submits the package.

Explain the restricted `runFullTrust` capability during submission. BuildFinch
is a Win32 Avalonia desktop app that uses the Windows credential store,
notification area and user-selected download folders. Test a Store flight
before public rollout, including tray behavior, startup and updates.
Increase the project version for each new submission.

Store installations use Store updates. The standalone GitHub updater and
rollback controls are disabled in that build. The Store job has no signing
credentials. The signed update manifest covers four packages. The signed checksum list also covers the AppImage, its zsync file, Flatpak and SBOM. Both exclude the MSIX. Use the Windows MSI for standalone installation.

To exercise packaging locally with PowerShell 7.3+ and the Windows SDK, run
from the repository root.

```powershell
./packaging/test-msix.ps1
./packaging/build-msix.ps1 -IdentityName Example.BuildFinch -Publisher CN=Example -PublisherDisplayName 'Example & Co' -TestOnly
```

## Signed GitHub updates

[Build installers](../.github/workflows/installers.yml) runs on pushes to protected
main. Three Windows runners and one Ubuntu runner start independently at the same commit. The
`tests` job runs the desktop, transfer and packaging checks. The `installers`
runner builds Windows x64, macOS arm64, macOS x64 and Linux x64 concurrently
in four PowerShell processes. Each process has its own .NET build directory
and packaging workspace. A failure stops the job. Once all four succeed,
the runner verifies the set together and creates one manifest. The `store`
job builds and validates the MSIX. Both packaging jobs read the first parent with a checkout
depth of two to distinguish version bumps from validation builds. The Ubuntu workflow builds the Linux bundles and SBOM. All four
jobs must succeed before signing. An uploaded artifact alone does not indicate
a successful run. Every successful build stores the installers, SHA256SUMS.txt and
updates.json together for seven days. The artifact name identifies the commit
and attempt. CI never reads Expo credentials. The interactive tray test stays local.

When the project version increases from the first parent, the workflow checks
the previous stable release and compares upgrade metadata for compatible versions starting with 3.10.2. A fresh
runner downloads all four artifacts by ID, regenerates the manifest and initial checksum list,
compares both files byte for byte and verifies each additional file against the Linux job’s SHA-256 output.
It appends the four verified entries and checks the signing key against
`actions-public-key.txt`. It signs both files with ECDSA P-256 and SHA-256.
The updater still uses the 64-byte P1363 signature in `updates.json.sig`.
Starting with 3.10.11, `SHA256SUMS.txt.sig` uses DER encoding for OpenSSL.
Preserve the ASCII checksum list with LF line endings exactly as downloaded.
The [verification guide](https://michealmueller.github.io/BuildFinch/signing/)
provides the public key and its SHA-256 fingerprint over the DER SubjectPublicKeyInfo.
Only that signing step receives BUILDFINCH_UPDATE_SIGNING_KEY from
the main-only update-signing environment. Never expose the key to PRs or build
tools. Rotating or losing it requires a new trusted transition or manual updates.

The draft job has release write access and no signing key. It verifies the
twelve non-Store files and successful main Secret scan, downloads the raw MSIX
by the Store job's artifact ID and checks its SHA-256 before creating a tag.
It labels the MSIX for Partner Center and compares all thirteen uploaded digests.
Use that result for routine releases. If independent verification is needed,
pass the twelve non-Store files in
`-Directory`, the separate MSIX path in `-StorePackage` and the Store job's
SHA-256 in `-StoreSha256` to `test-release.ps1` with `-DraftId`. The user reviews
and publishes in GitHub Releases. A draft alone does not trigger app updates.
Use the original draft job for retries. A failed job may leave a partial draft.
The workflow permits unsigned OS installers while publisher certificates are
unavailable. Review that policy and the draft notes before enabling OS signing.

## Local feed and upgrade tests

Run `./packaging/test-signing.ps1` to test the signing command sequence, timestamp requirements, identity mismatches and rejection handling with offline test doubles. For a previous stable release of 3.10.2 or later, run `./packaging/verify.ps1 -UpgradeFrom $previousVersion` with both versions in `dist`. The previous MSI and both previous PKGs are required for comparison. Without `-UpgradeFrom`, the checks still pin the upgrade and bundle identifiers, inspect the compiled MSI action sequence and check for unexpected data removal. The [WiX major upgrade policy](https://docs.firegiant.com/wix/schema/wxs/majorupgrade/) schedules removal inside the installer transaction.

Verification writes `dist/updates.json` and `dist/SHA256SUMS.txt` for the four evaluation packages. To test locally, choose **Updates → Update settings → Browse**, select `dist`, then **Save & check**. GitHub is the default when no update source has been saved. A saved choice in the user's `update-source.json` overrides this default.

For a manual mirror, place the final verified files in one trusted HTTPS directory or read-only share. Publish the listing last. Include only targets that are actually present. The listing is limited to 16 KiB, with a three-part numeric version and standard filenames such as `BuildFinch-3.10.14-osx-arm64.pkg`. HTTPS redirects, credentials in the address, query strings and fragments are unsupported. The app constructs package links from the configured directory, version and platform. Anyone able to replace files in the directory can offer an update, so restrict write access. Verify publisher signatures before installing.

```json
{"product":"BuildFinch","version":"3.0.0","targets":["win-x64","osx-arm64","osx-x64","linux-x64"]}
```

## Upgrading from older installations

Version 3.10.2 introduced a new Windows upgrade code, macOS bundle
identifier and local profile. Earlier installations require a fresh install.
Keep the MSI upgrade code and `org.buildfinch.desktop` identifier
stable for subsequent upgrades. Verify rollback only between compatible builds.

For an existing vendor-specific deployment the maintainer can provide a private
`upgrade-profile.json` containing only the prior two-part vendor prefix and
original project ID. Place it beside `settings.json` before first launch.
Never commit it or include it in a release. For example, in a test profile use
`{"Prefix":"org.example","Project":"11111111-2222-4333-8444-555555555555"}`.
The app copies the old OS-stored token only when the new entry is empty and
verifies the new entry before deleting the old one. The profile keeps earlier
root-level filters and alerts associated with the original project. Only
matching Linux and macOS startup entries for the same executable migrate.

Without a profile, connect again if prompted. The app can associate old
root-level data with a project when an existing offline catalog identifies it.
Otherwise it uses separate project folders to avoid mixing accounts. History,
favorites and recent projects retain their existing keys.

## Distribution checks

Run `./packaging/test-readiness.ps1` on the staged tree and confirm the
release workflow passed for the reviewed commit. Distribute the six packages, zsync file, SBOM, checksum list, update manifest and both signatures together. Reserve the MSIX for Partner Center. Exclude personal profiles, private operator notes,
local build folders, backups and previous packages. Keep credential material
outside the repository. Publishing a release requires a separate decision.

## Production signing

Signed builds go to `dist/signed` only after the signing checks pass. Keep keys in the operating system's certificate store or keychain. Keep the evaluation packages separate. Recompute the checksums of the final signed artifacts before any distribution.

**Windows** requires PowerShell 7.3+, the Windows SDK and a current-user code signing certificate with a private key. Supply its public thumbprint through `BUILDFINCH_WINDOWS_THUMBPRINT` and run the following command.

```powershell
./packaging/build.ps1 -Targets win-x64 -SignWindows
```

The build signs BuildFinch.dll and BuildFinch.exe before WiX runs, then signs the MSI. Each signature uses SHA-256 and an RFC 3161 timestamp. [SignTool](https://learn.microsoft.com/en-us/windows/desktop/SecCrypto/signtool) and PowerShell check trust, the timestamp and the selected signer.

**macOS** requires a Mac, PowerShell 7.3+, .NET SDK, Xcode command line tools, matching Developer ID Application and Developer ID Installer identities, and a saved notarytool keychain profile. This command submits both packages to Apple. Run it only in the authorized release environment.

```powershell
./packaging/release-macos.ps1 -ApplicationIdentity $applicationIdentity -InstallerIdentity $installerIdentity -KeychainProfile $profileName
```

The release script signs nested code before the hardened app, enables the [.NET JIT entitlement](https://learn.microsoft.com/dotnet/core/deploying/macos), builds a signed installer, then awaits [Apple notarization](https://developer.apple.com/documentation/security/resolving-common-notarization-issues). It requires Accepted status, staples and validates the ticket and runs Gatekeeper assessment. Use `-Targets osx-arm64` or `-Targets osx-x64` for one architecture.

## Validation and release checklist

- On Windows, check the tray after installation. Preserve the executable path during upgrades to retain the tray identity. Choose the finch icon in Windows taskbar settings and verify the preference after relaunch. Run `dotnet run --project tests/TraySmoke` in an interactive Windows session for registration and recovery checks.
- On each target OS, install the previous compatible build with a disposable test profile. Save a credential, star a build, finish a download and change settings. Quit from the tray, upgrade in place to the candidate build and check there is one app, the expected startup page, prior preferences, favorite, history, and a successful launch with the stored credential. Review any system keychain prompts. Confirm the Windows installer rejects a downgrade. On Linux, extract into a fresh directory and reuse the same OS account.

- verify.ps1 extracts the embedded MSI cabinet with WiX and checks the application, runtime, shortcut, version and upgrade policy. It checks both PKG distributions and package payload checksums, file permissions, bundle metadata and Mach-O CPU type. It checks the Linux x64 ELF header, executable permissions, runtime and native libraries. It generates the SHA-256 list after all checks pass.
- For Windows distribution, sign the executable and installer with the organization's code-signing credentials and test install, Start menu launch, upgrade and uninstall in a clean Windows environment.
- On macOS, validate each architecture on its target OS. For public distribution, sign the nested native libraries and app using Developer ID Application with appropriate hardened-runtime settings for .NET, package using Developer ID Installer, notarize and staple. Follow [Microsoft's macOS deployment guidance](https://learn.microsoft.com/en-us/dotnet/core/deploying/macos). Check the app signature with codesign, the final package signature with pkgutil, and Gatekeeper acceptance with spctl. Test the actual installer and launch from Applications.
- Verify Settings → Expo permissions with a limited Expo token and a separate administrator token. Try switching projects, losing access and reconnecting. Confirm administrator payment controls disappear with limited access.
- Check first-run connection, theme changes, QR, clipboard, file picker, download and diagnostics on all target operating systems. Check tray menu actions and restore after closing, including Linux desktops without a tray host. Recompute checksums after signing or changing any artifact.

## Store submission assistant

After publishing, open the Store submission assistant run summary. Set LAST_STORE_VERSION to the last submitted version in repository variables. Without a baseline the assistant shows only the current release notes. Optionally set STORE_PRODUCT_ID for a product link. To regenerate notes for the latest release, dispatch the workflow from main with the last submitted version while the Store artifact is available. Review the combined notes and upload manually.
