#!/bin/bash
# Makes VERA an app that opens with a double click, in dist/. Runs on a Mac.
#   tools/make-app.sh            for this Mac: dist/VERA.app
#   tools/make-app.sh mac-intel  for Macs with an Intel processor: dist/mac-intel/VERA.app
#   tools/make-app.sh windows    for Windows: the folder dist/windows/VERA, opened with VERA.exe
# .NET is inside, so nothing else has to be installed.
set -euo pipefail
cd "$(dirname "$0")/.."

make() { # runtime, folder, more options
  rm -rf "$2"
  dotnet publish src/Vera.Desktop -c Release -r "$1" --self-contained -o "$2" -p:DebugType=none -p:DebugSymbols=false "${@:3}"
  # A tester's own settings are not for others.
  rm -f "$2/appsettings.Local.json"
  find "$2" -name "*.pdb" -delete
  # The browser tools of Playwright: nothing in VERA uses them yet, and a Mac can't sign an app with them in it.
  rm -rf "$2/.playwright"
}

mac() { # runtime, folder of the app
  local app="$2/VERA.app"
  rm -rf "$app"
  mkdir -p "$app/Contents/Resources"
  make "$1" "$app/Contents/MacOS"
  mv "$app/Contents/MacOS/Vera.Desktop" "$app/Contents/MacOS/VERA"
  cp src/Vera.Desktop/Assets/vera.icns "$app/Contents/Resources/"
  local version
  version=$(dotnet msbuild src/Vera.Desktop -getProperty:Version)
  cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>VERA</string>
  <key>CFBundleDisplayName</key><string>VERA</string>
  <key>CFBundleIdentifier</key><string>vera.desktop</string>
  <key>CFBundleExecutable</key><string>VERA</string>
  <key>CFBundleIconFile</key><string>vera</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
  # Signed for this computer only: without an Apple developer account other Macs warn the first time it is opened.
  codesign --force --deep --sign - "$app"
  codesign --verify --deep --strict "$app"
  echo "Made $app"
}

case "${1:-mac}" in
  mac) if [ "$(uname -m)" = arm64 ]; then mac osx-arm64 dist; else mac osx-x64 dist; fi ;;
  mac-intel) mac osx-x64 dist/mac-intel ;;
  windows)
    make win-x64 dist/windows/VERA -p:VeraHostTfm=net10.0-windows10.0.19041.0
    mv dist/windows/VERA/Vera.Desktop.exe dist/windows/VERA/VERA.exe
    echo "Made dist/windows/VERA" ;;
  *) echo "Use: tools/make-app.sh [mac|mac-intel|windows]" >&2; exit 1 ;;
esac
