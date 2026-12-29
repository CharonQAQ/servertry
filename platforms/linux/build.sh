#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
version=$(cat VERSION)
arch=$(dpkg --print-architecture)
dir="bin/linux-$arch"
mkdir -p "$dir/DEBIAN" "$dir/usr/bin" "$dir/usr/share/applications" "$dir/usr/share/icons/hicolor/256x256/apps" "$dir/usr/share/doc/servertry" dist
(cd platforms/link && go test ./... && go build -trimpath -buildmode=c-archive -o "../../bin/link.a" .)
install -m644 "$(go env GOROOT)/LICENSE" "$dir/usr/share/doc/servertry/Go-LICENSE"
cc -std=c11 -O2 -Wall -Werror=implicit-function-declaration -Wformat=2 -Werror=format-security \
  -DVERSION="\"$version\"" platforms/linux/servertry.c -o "$dir/usr/bin/servertry" \
  bin/link.a -lpthread -ldl $(pkg-config --cflags --libs libadwaita-1 x11 xscrnsaver xtst)
install -m644 platforms/linux/servertry.desktop "$dir/usr/share/applications/io.github.charonqaq.servertry.desktop"
desktop-file-validate "$dir/usr/share/applications/io.github.charonqaq.servertry.desktop"
python3 scripts/icon.py "$dir/usr/share/icons/hicolor/256x256/apps/io.github.charonqaq.servertry.png"
install -m644 LICENSE "$dir/usr/share/doc/servertry/copyright"
cat > "$dir/DEBIAN/control" <<EOF
Package: servertry
Version: $version
Architecture: $arch
Section: utils
Priority: optional
Maintainer: CharonQAQ <158310983+CharonQAQ@users.noreply.github.com>
Depends: libadwaita-1-0 (>= 1.4), libgtk-4-1 (>= 4.12), libglib2.0-0t64 (>= 2.80), libxtst6, libxss1, libx11-6, libc6 (>= 2.38)
Suggests: brightnessctl
Description: Native multi-display black screen and host dashboard
EOF
for mode in light dark; do
  if [[ "$mode" == dark && -n "${SERVERTRY_PREVIEW:-}" ]]; then export SERVERTRY_PREVIEW=linux-dark.png; fi
  SERVERTRY_THEME=$mode GDK_BACKEND=x11 GSK_RENDERER=cairo GTK_A11Y=none timeout 25 dbus-run-session -- xvfb-run -a env SERVERTRY_XVFB_TEST=1 "$dir/usr/bin/servertry" --smoke-test
done
deb="dist/servertry-$version-linux-$arch.deb"
dpkg-deb --root-owner-group --build "$dir" "$deb"
dpkg-deb --info "$deb"
dpkg-deb --contents "$deb"
