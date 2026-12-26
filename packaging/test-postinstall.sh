#!/bin/sh
# Exercise the actual hook with shell functions in place of the macOS tools.
set -eu
hook="$(dirname "$0")/macos/postinstall"
stat() { echo "$console_uid"; }
pgrep() { [ "$*" = "-x -u $console_uid Installer" ] && [ "$interactive" = yes ]; }
launchctl() { echo "$*"; return "$launch_status"; }

check() {
    name=$1 console_uid=$2 interactive=$3 COMMAND_LINE_INSTALL=$4 volume=$5 launch_status=$6 expected=$7
    actual=$(set -- package /Applications "$volume"; . "$hook")
    if [ "$actual" != "$expected" ]; then
        echo "Unexpected launch for $name ($actual)" >&2
        exit 1
    fi
    echo "Passed $name"
}

launch='asuser 501 /usr/bin/sudo -n -H -u #501 /usr/bin/open /Applications/QuantumOps.app'
check interactive 501 yes '' / 0 "$launch"
check launch-failure-is-nonfatal 501 yes '' / 1 "$launch"
check unattended 501 yes 1 / 0 ''
check no-installer 501 no '' / 0 ''
check login-window 0 yes '' / 0 ''
check invalid-user unknown yes '' / 0 ''
check other-volume 501 yes '' /Volumes/Other 0 ''
