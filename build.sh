#!/bin/bash
# Builds MonitorOff.app. Requires Xcode Command Line Tools (xcode-select --install).
set -euo pipefail
cd "$(dirname "$0")"

APP="MonitorOff.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp Info.plist "$APP/Contents/Info.plist"
cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"

swiftc -O \
    -target arm64-apple-macos13.0 \
    -import-objc-header Bridging-Header.h \
    -F /System/Library/PrivateFrameworks \
    -framework AppKit \
    -framework Carbon \
    -framework DisplayServices \
    main.swift \
    -o "$APP/Contents/MacOS/MonitorOff"

codesign --force --sign - "$APP"

# Nudge the Finder/Dock icon caches so a rebuilt icon shows up immediately.
touch "$APP"

echo
echo "Built $APP"
echo "Install it:            ./install.sh        (copies to /Applications and launches)"
echo "Build a shareable DMG: ./make-dmg.sh"
