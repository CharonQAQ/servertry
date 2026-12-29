#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
version=$(cat VERSION)
root=bin/mac
app="$root/servertry.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$root/servertry.iconset" dist
cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>io.github.charonqaq.servertry</string>
  <key>CFBundleName</key><string>servertry</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleIconFile</key><string>servertry.icns</string>
  <key>CFBundleExecutable</key><string>servertry</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
EOF
plutil -lint "$app/Contents/Info.plist"
python3 scripts/icon.py "$root/icon.png"
for n in 16 32 128 256 512; do
  sips -z "$n" "$n" "$root/icon.png" --out "$root/servertry.iconset/icon_${n}x${n}.png" >/dev/null
  sips -z "$((2*n))" "$((2*n))" "$root/icon.png" --out "$root/servertry.iconset/icon_${n}x${n}@2x.png" >/dev/null
done
iconutil -c icns "$root/servertry.iconset" -o "$app/Contents/Resources/servertry.icns"
cp LICENSE "$app/Contents/Resources/"
exe="$app/Contents/MacOS/servertry"
for cpu in arm64 x86_64; do
  xcrun swiftc -swift-version 5 -O -target "$cpu-apple-macosx13.0" platforms/macos/Servertry.swift -o "$root/$cpu"
done
lipo -create "$root/arm64" "$root/x86_64" -output "$exe"
lipo "$exe" -verify_arch arm64 x86_64
codesign --force --sign - "$app"
codesign --verify --strict "$app"
python3 - "$exe" <<'PY'
import os, subprocess, sys
for dark in ("0", "1"):
    env = dict(os.environ, SERVERTRY_DARK=dark)
    if dark == "1" and "SERVERTRY_PREVIEW" in env:
        env["SERVERTRY_PREVIEW"] = "macos-dark.png"
    subprocess.run([sys.argv[1], "--smoke-test"], env=env, check=True, timeout=45)
PY
ditto -c -k --keepParent "$app" "dist/servertry-$version-macos-universal.zip"
