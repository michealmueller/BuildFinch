#!/usr/bin/env bash
set -euo pipefail

source_dir=${1:?Expected a built wiki directory}
remote=${2:?Expected a wiki repository}
initial=${3:?Expected the approved initial Home commit}
revision=$(git rev-parse HEAD)
test -s "$source_dir/Home.md"
test -s "$source_dir/_Sidebar.md"

# The dedicated Wiki is a mirror. Never check out or execute remote files.
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
git clone --quiet --no-checkout --depth 1 "$remote" "$work/wiki"
head=$(git -C "$work/wiki" rev-parse HEAD)
if [[ "$head" != "$initial" ]]; then
  last=$(git -C "$work/wiki" log -1 --format='%ae %s')
  if [[ ! "$last" =~ ^41898282\+github-actions\[bot\]@users\.noreply\.github\.com\ Sync\ (QuantumOps|BuildFinch)\ guides\ [0-9a-f]{40}$ ]]; then
    echo 'Wiki changed outside the sync workflow. Review it before publishing.' >&2
    exit 1
  fi
fi

cp -R "$source_dir/." "$work/wiki/"
cd "$work/wiki"
git read-tree HEAD
git add -A
if git diff --cached --quiet; then
  echo 'Wiki already up to date.'
  exit 0
fi
git -c 'user.name=github-actions[bot]' -c 'user.email=41898282+github-actions[bot]@users.noreply.github.com' \
  commit -m "Sync BuildFinch guides $revision"
git push origin HEAD
