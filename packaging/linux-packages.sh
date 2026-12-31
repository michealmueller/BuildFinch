#!/usr/bin/env bash
set -euo pipefail
publish=$(realpath "$1")
version=$2
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
id=org.buildfinch.desktop
app_id=io.github.michealmueller.BuildFinch
image="BuildFinch-$version-x86_64.AppImage"
dist="$PWD/dist"
mkdir -p dist
output="$PWD/dist/BuildFinch-$version-linux-x64"
work=$(mktemp -d)
for file in BuildFinch BuildFinch-LICENSE.txt DnsClient-LICENSE.txt; do
  test -s "$publish/$file"
done
cmp LICENSE "$publish/BuildFinch-LICENSE.txt"
cmp docs/DnsClient-LICENSE.txt "$publish/DnsClient-LICENSE.txt"
cp pages/assets/finch.svg "$work/$id.svg"
sed -e "s/@VERSION@/$version/g" -e "s/@DATE@/$(date -u +%F)/g" \
  packaging/BuildFinch.metainfo.xml > "$work/$app_id.metainfo.xml"
cd "$work"
rsvg-convert --width 256 --height 256 --keep-aspect-ratio --page-width 256 --page-height 256 \
  --output "$id.png" "$id.svg"
cat > "$id.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=BuildFinch
Comment=Track Expo EAS builds and download mobile packages
Exec=BuildFinch
Icon=$id
Terminal=false
Categories=Development;
Keywords=Expo;EAS;Android;iOS;APK;
EOF
desktop-file-validate "$id.desktop"
mkdir -p AppDir/usr/bin
cp -a "$publish/." AppDir/usr/bin/
config=AppDir/usr/bin/BuildFinch.runtimeconfig.json
jq -e '.runtimeOptions.configProperties["BuildFinch.PortableLinux"] = true' "$publish/BuildFinch.runtimeconfig.json" > "$config"
chmod +x AppDir/usr/bin/BuildFinch
sed "s/^Icon=.*/Icon=$app_id/" "$id.desktop" > "AppDir/$app_id.desktop"
desktop-file-validate "AppDir/$app_id.desktop"
cp "$id.png" "AppDir/$app_id.png"
ln -s "$app_id.png" AppDir/.DirIcon
install -Dm644 "$id.png" "AppDir/usr/share/icons/hicolor/256x256/apps/$app_id.png"
install -Dm644 "AppDir/$app_id.desktop" "AppDir/usr/share/applications/$app_id.desktop"
install -Dm644 "$app_id.metainfo.xml" "AppDir/usr/share/metainfo/$app_id.metainfo.xml"
appstreamcli validate-tree --no-net AppDir
cat > AppDir/AppRun <<'EOF'
#!/bin/sh
exec "$APPDIR/usr/bin/BuildFinch" "$@"
EOF
chmod +x AppDir/AppRun
curl -fsSL --retry 3 https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64 -o runtime
echo '2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  runtime' | sha256sum -c -
# Fill the runtime's reserved ELF section in place. Keep the SquashFS offset unchanged.
update='gh-releases-zsync|michealmueller|BuildFinch|latest|BuildFinch-*-x86_64.AppImage.zsync'
read -r size offset < <(objdump -h runtime | awk '$2 == ".upd_info" {print $3, $6}')
(( 16#$size > ${#update} ))
printf '%s\0' "$update" | dd of=runtime bs=1 seek=$((16#$offset)) conv=notrunc status=none
mksquashfs AppDir filesystem -noappend -all-root -comp gzip -no-progress
cat runtime filesystem > "$dist/$image"
chmod +x "$dist/$image"
test "$("$dist/$image" --appimage-updateinformation)" = "$update"
(
  cd "$dist"
  url="https://github.com/michealmueller/BuildFinch/releases/download/$version/$image"
  zsyncmake -u "$url" -o "$image.zsync" "$image"
  grep -aFxq "Filename: $image" "$image.zsync"
  grep -aFxq "URL: $url" "$image.zsync"
  grep -aFxq "Length: $(stat -c %s "$image")" "$image.zsync"
  grep -aFxq "SHA-1: $(sha1sum "$image" | cut -d' ' -f1)" "$image.zsync"
)
"$dist/$image" --appimage-extract >/dev/null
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
cp "$id.png" "flat/files/share/icons/hicolor/256x256/apps/$id.png"
# Preserve the standalone Flatpak's existing ID and profile. Its launcher and
# metadata must match that ID even though the AppImage uses the GitHub ID.
mkdir -p flat/files/share/metainfo
sed -e "s|<id>.*</id>|<id>$id</id>|" \
    -e "s|<launchable type=\"desktop-id\">.*</launchable>|<launchable type=\"desktop-id\">$id.desktop</launchable>|" \
  "$app_id.metainfo.xml" > "flat/files/share/metainfo/$id.metainfo.xml"
appstreamcli validate-tree --no-net flat/files
appstreamcli compose --no-net --prefix=/ --origin="$id" \
  --data-dir=flat/files/share/app-info/xmls --icons-dir=flat/files/share/app-info/icons/flatpak flat/files
test -s "flat/files/share/app-info/xmls/$id.xml.gz"
for size in 64x64 128x128; do
  test -s "flat/files/share/app-info/icons/flatpak/$size/$id.png"
done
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
jq -e '.runtimeOptions.configProperties |
  ."BuildFinch.PortableLinux" == true and ."BuildFinch.Store" != true' \
  unpacked/files/bin/BuildFinch.runtimeconfig.json >/dev/null
diff -qr flat/files unpacked/files
test -s "$output.flatpak"
