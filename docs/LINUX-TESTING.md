# Linux package testing

Use an x86-64 Ubuntu 24.04 desktop or Ubuntu 24.04 under WSL2 with WSLg.
Use a test account with no existing BuildFinch Flatpak or Expo credentials.
The commands below build local test artifacts from the current commit. They
do not sign, publish or submit anything.

## Set up the test account

Run these commands in Bash. Flatpak installs the tools and runtime for the
current Linux user. The standalone bundle uses Freedesktop 25.08. The newer
SDK exercises the source build independently of the bundle runtime.

```bash
sudo apt-get update
sudo apt-get install -y dotnet-sdk-10.0 git appstream appstream-compose binutils \
  flatpak flatpak-builder ostree desktop-file-utils librsvg2-bin squashfs-tools \
  zsync curl jq xvfb xauth dbus-x11 xdg-desktop-portal xdg-desktop-portal-gtk \
  libice6 libsm6 libfontconfig1 libx11-6 libxrandr2 libxi6 libxcursor1 libxext6
flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
flatpak install --user flathub org.flatpak.Builder org.freedesktop.Platform//25.08 \
  org.freedesktop.Sdk//26.08 org.freedesktop.Sdk.Extension.dotnet10//26.08
```

## Verify an offline publish

From the repository root, export two clean source trees onto the Linux
filesystem. This avoids reusing Windows build outputs or passing a local
profile to the build. The first restore needs network access. The second
uses a new package directory and the first restore's read-only cache.

```bash
set -eo pipefail
work=$(mktemp -d "$HOME/buildfinch-test.XXXXXXXX")
echo "$work"
for copy in seed test; do
  mkdir "$work/$copy"
  git archive HEAD src/BuildFinch LICENSE docs/DnsClient-LICENSE.txt packaging pages/assets/finch.svg |
    tar -x -C "$work/$copy"
done
dotnet restore "$work/seed/src/BuildFinch" -r linux-x64 --packages "$work/cache"
flatpak run --command=sh --unshare=network --filesystem="$work/test" \
  --filesystem="$work/cache:ro" --cwd="$work/test" --env="FEED=$work/cache" \
  org.freedesktop.Sdk//26.08 -ec '
    export PATH="/usr/lib/sdk/dotnet10/bin:$PATH" DOTNET_ROOT=/usr/lib/sdk/dotnet10
    export DOTNET_CLI_HOME="$PWD/cli" NUGET_PACKAGES="$PWD/packages"
    dotnet restore src/BuildFinch -r linux-x64 --source "$FEED" -p:NuGetAudit=false
    dotnet publish src/BuildFinch -c Release -r linux-x64 --self-contained \
      --no-restore -o "$PWD/published"
    test -x published/BuildFinch'
```

If the SDK requires other runtime packs, check the SDK versions and refresh
the dependency cache before retrying offline. This checks whether .NET can
publish with prefetched packages. A Flathub submission still needs its own
independent dependency and source review.

## Check the bundles

In the same shell, return to an online environment for the pinned AppImage
runtime download. Use the temporary tree so the test cannot overwrite release
files in the checkout.

```bash
cd "$work/test"
version=$(dotnet msbuild src/BuildFinch/BuildFinch.csproj -getProperty:Version)
mkdir tmp
TMPDIR="$PWD/tmp" bash packaging/linux-packages.sh "$PWD/published" "$version"
meta=$(find tmp -path '*/AppDir/usr/share/metainfo/*.metainfo.xml' -print -quit)
appstreamcli validate "$meta"
flatpak run --filesystem="$PWD:ro" --command=flatpak-builder-lint \
  org.flatpak.Builder appstream "$PWD/$meta"
```

The script checks the extracted AppImage and its update information, runs
the app under Xvfb, validates the desktop entries and MetaInfo, generates
the standalone Flatpak catalog and compares the imported files to the inputs.
Keep screenshot URLs pinned to reviewed sample images. Reassess the OARS
`social-info` rating if diagnostic sharing changes.

## Exercise the installed sandbox

On the test desktop, confirm there is no existing installation or profile
for `org.buildfinch.desktop` before installing the local bundle.

```bash
flatpak install --user --bundle "dist/BuildFinch-$version-linux-x64.flatpak"
flatpak info --user --show-permissions org.buildfinch.desktop
printf 'BuildFinch fixture\n' > probe.txt
sha256sum probe.txt
flatpak run --user org.buildfinch.desktop
```

- Open **Tools → File verification** and choose `probe.txt`. Compare the
  displayed digest with the terminal output. The file picker uses the
  desktop and document portals. Preserve the session's `XDG_RUNTIME_DIR`
  so the portal returns a path the sandbox can read.
- In **Notifications**, select **Test pop-up**. Check that it appears and
  dismisses. BuildFinch draws its own notification window.
- Check **Updates** for external package management. Close and relaunch
  the app to confirm preferences persist.
- The sandbox permits networking, X11, shared IPC, graphics and the tray
  watcher. It has no blanket home-directory or Secret Service permission.
  If the keyring is unavailable, use session-only mode. Automatic downloads
  are disabled in that mode.
- Use the [focused download and loopback checks](TESTING.md#focused-local-checks)
  for simulated transfers. A live Expo transfer, keyring integration and
  tray behavior on a full desktop require separate testing.

The standalone bundle's historical ID and external screenshot URLs do not
meet Flathub repository rules. Keep them separate from the GitHub-based
AppStream identity. A local pass does not imply store approval.
