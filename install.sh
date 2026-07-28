#!/bin/bash
# Builds MonitorOff and installs it into /Applications.
set -euo pipefail
cd "$(dirname "$0")"

APP="MonitorOff.app"
DEST="/Applications/$APP"

./build.sh

# A running copy holds its own bundle open — quit it before replacing.
if pgrep -x MonitorOff >/dev/null; then
    echo "Quitting the running MonitorOff…"
    osascript -e 'quit app "MonitorOff"' 2>/dev/null || pkill -x MonitorOff || true
    sleep 1
fi

rm -rf "$DEST"
cp -R "$APP" "$DEST"
touch "$DEST"

echo
echo "Installed $DEST"
open "$DEST"
echo "MonitorOff is running — look for the display icon in the menu bar."
echo "To launch it at login: System Settings → General → Login Items → +"
