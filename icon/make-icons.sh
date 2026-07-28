#!/bin/bash
# Regenerates the app icon for both platforms from icon/MonitorOffIcon.swift.
# Only needed if you change the artwork — the results are checked in.
set -euo pipefail
cd "$(dirname "$0")"

BUILD=".build"
rm -rf "$BUILD"
mkdir -p "$BUILD"

swiftc -O MonitorOffIcon.swift -o "$BUILD/makeicon"
"$BUILD/makeicon" "$BUILD"

# macOS: .icns for the app bundle.
mkdir -p ../Resources
iconutil -c icns "$BUILD/MonitorOff.iconset" -o ../Resources/AppIcon.icns

# Windows: .ico for the exe, the tray and the installer.
mkdir -p ../windows/MonitorOff/Resources
cp "$BUILD/MonitorOff.ico" ../windows/MonitorOff/Resources/MonitorOff.ico

cp "$BUILD/icon-1024.png" icon-1024.png

rm -rf "$BUILD"
echo "Wrote Resources/AppIcon.icns, windows/MonitorOff/Resources/MonitorOff.ico, icon/icon-1024.png"
