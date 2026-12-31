#!/usr/bin/env bash
set -euo pipefail
root=$(realpath "$1")
version=$2
for rid in linux-x64 win-x64 osx-arm64 osx-x64; do
  test -s "$root/$rid/BuildFinch.deps.json"
done
mkdir -p dist
out="$PWD/dist/BuildFinch-$version.cdx.json"
work=$(mktemp -d)
cd "$work"
curl -fsSL --retry 3 https://github.com/anchore/syft/releases/download/v1.58.0/syft_1.58.0_linux_amd64.tar.gz -o syft.tar.gz
echo '8bf6b1b9f1cd0b9eaca595f8f4b45f5d2815850a5b0f78d31fac0023772d24e8  syft.tar.gz' | sha256sum -c -
tar -xzf syft.tar.gz syft
SYFT_CHECK_FOR_APP_UPDATE=false ./syft scan "dir:$root" --source-name BuildFinch --source-version "$version" -o "cyclonedx-json=$out"
jq -e --arg version "$version" '
  .bomFormat == "CycloneDX" and .metadata.component.name == "BuildFinch" and
  .metadata.component.version == $version and
  any(.components[]; (.name | ascii_downcase) == "avalonia") and
  any(.components[]; (.name | ascii_downcase) == "qrcoder")
' "$out"
