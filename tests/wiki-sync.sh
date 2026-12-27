#!/usr/bin/env bash
set -euo pipefail
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
repo="$work/remote.git"
git init -q --bare -b master "$repo"
git init -q -b master "$work/seed"
echo Welcome > "$work/seed/Home.md"
seed() {
  git -C "$work/seed" add -A
  git -C "$work/seed" -c user.name=Example -c user.email=example@example.org commit -qm "Home edit"
  git -C "$work/seed" push -q "$repo" HEAD
}
seed
current() { git -C "$repo" rev-parse HEAD; }
initial=$(current)
sync_guides() { bash docs/sync-wiki.sh "$work/output/wiki" "file://$repo" "$initial"; }
pwsh -NoProfile -File docs/build-guides.ps1 -OutputDirectory "$work/output"
echo Temporary > "$work/output/wiki/Example.md"
sync_guides
first=$(current)
test "$first" != "$initial"
git -C "$repo" show HEAD:Home.md | cmp - "$work/output/wiki/Home.md"
git -C "$repo" cat-file -e HEAD:images/Home.png
git -C "$repo" cat-file -e HEAD:Example.md
sync_guides
test "$first" = "$(current)"
rm "$work/output/wiki/Example.md"
sync_guides
if git -C "$repo" cat-file -e HEAD:Example.md 2>/dev/null; then exit 1; fi
git -C "$work/seed" pull -q --ff-only "$repo" master
echo Manual >> "$work/seed/Home.md"
seed
manual=$(current)
if sync_guides; then echo 'Manual change was overwritten' >&2; exit 1; fi
test "$manual" = "$(current)"
echo 'Wiki sync checks passed.'
