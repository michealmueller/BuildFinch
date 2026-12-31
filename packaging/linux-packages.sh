#!/usr/bin/env bash
set -euo pipefail
publish=$(realpath "$1")
version=$2
id=org.buildfinch.desktop
mkdir -p dist
output="$PWD/dist/BuildFinch-$version-linux-x64"
work=$(mktemp -d)
for file in BuildFinch BuildFinch-LICENSE.txt DnsClient-LICENSE.txt; do
  test -s "$publish/$file"
done
cmp LICENSE "$publish/BuildFinch-LICENSE.txt"
cmp docs/DnsClient-LICENSE.txt "$publish/DnsClient-LICENSE.txt"
cp pages/assets/finch.svg "$work/$id.svg"
cd "$work"
cat > "$id.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=BuildFinch
Exec=BuildFinch
Icon=$id
Terminal=false
Categories=Development;
EOF
desktop-file-validate "$id.desktop"
mkdir -p AppDir/usr/bin
cp -a "$publish/." AppDir/usr/bin/
config=AppDir/usr/bin/BuildFinch.runtimeconfig.json
jq -e '.runtimeOptions.configProperties["BuildFinch.PortableLinux"] = true' "$publish/BuildFinch.runtimeconfig.json" > "$config"
chmod +x AppDir/usr/bin/BuildFinch
cp "$id.desktop" "$id.svg" AppDir/
ln -s "$id.svg" AppDir/.DirIcon
cat > AppDir/AppRun <<'EOF'
#!/bin/sh
exec "$APPDIR/usr/bin/BuildFinch" "$@"
EOF
chmod +x AppDir/AppRun
curl -fsSL --retry 3 https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64 -o runtime
echo '2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  runtime' | sha256sum -c -
mksquashfs AppDir filesystem -noappend -all-root -comp gzip -no-progress
cat runtime filesystem > "$output.AppImage"
chmod +x "$output.AppImage"
"$output.AppImage" --appimage-extract >/dev/null
test -x squashfs-root/AppRun
test -x squashfs-root/usr/bin/BuildFinch
diff -qr AppDir squashfs-root
# Launch the extracted AppImage without FUSE or a real desktop profile.
exit_code=0
HOME="$work" APPDIR="$work/squashfs-root" xvfb-run -a timeout 8s squashfs-root/AppRun || exit_code=$?
if [[ $exit_code != 124 ]]; then echo "Unexpected startup exit: $exit_code"; exit 1; fi

# The self-contained publish needs no SDK or compiler inside the sandbox.
mkdir -p flat/files/{bin,share/applications,share/icons/hicolor/256x256/apps}
cp -a AppDir/usr/bin/. flat/files/bin/
cp "$id.desktop" flat/files/share/applications/
rsvg-convert --width 256 --height 256 --keep-aspect-ratio --page-width 256 --page-height 256 \
  --output "flat/files/share/icons/hicolor/256x256/apps/$id.png" "$id.svg"
cat > flat/metadata <<EOF
[Application]
name=$id
runtime=org.freedesktop.Platform/x86_64/25.08
command=BuildFinch
EOF
flatpak build-finish --share=network --share=ipc --socket=x11 --device=dri \
  --talk-name=org.kde.StatusNotifierWatcher flat
flatpak build-export repo flat stable
flatpak build-bundle --runtime-repo=https://flathub.org/repo/flathub.flatpakrepo repo "$output.flatpak" "$id" stable
ostree --repo=check-repo init --mode=archive-z2
flatpak build-import-bundle check-repo "$output.flatpak"
ostree --repo=check-repo checkout --user-mode "app/$id/x86_64/stable" unpacked
test -x unpacked/files/bin/BuildFinch
diff -qr flat/files/bin unpacked/files/bin
test -s "$output.flatpak"
