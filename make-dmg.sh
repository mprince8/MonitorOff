#!/bin/bash
# Packages MonitorOff.app into a distributable drag-to-Applications DMG.
set -euo pipefail
cd "$(dirname "$0")"

APP="MonitorOff.app"
VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" Info.plist)
DMG="MonitorOff-$VERSION.dmg"
VOLNAME="MonitorOff $VERSION"
STAGE=".dmg-stage"

[ -d "$APP" ] || ./build.sh

rm -rf "$STAGE" "$DMG"
mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"

# Give the mounted volume the app's own icon.
cp Resources/AppIcon.icns "$STAGE/.VolumeIcon.icns"
if command -v SetFile >/dev/null 2>&1; then
    SetFile -a C "$STAGE" || true
fi

hdiutil create \
    -volname "$VOLNAME" \
    -srcfolder "$STAGE" \
    -ov -format UDZO \
    "$DMG" >/dev/null

rm -rf "$STAGE"

echo "Built $DMG ($(du -h "$DMG" | cut -f1))"
echo "Open it and drag MonitorOff onto Applications."
