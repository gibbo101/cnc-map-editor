#!/usr/bin/env bash
# Builds the Windows and Linux downloads into publish/release/. Uploads nothing.
# The version is the one in Directory.Build.props.
set -euo pipefail
cd "$(dirname "$0")"
export PATH="$HOME/.dotnet:$PATH"

VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
OUT=publish/release
mkdir -p "$OUT"
rm -f "$OUT"/cnc-map-editor-windows-x64.zip "$OUT"/cnc-map-editor-linux-x64.tar.gz

build() {
    local rid="$1" work
    work="$(mktemp -d "$OUT/build.XXXXXX")"
    local dir="$work/cnc-map-editor"
    # The two programs share one copy of the .NET runtime.
    dotnet publish MobiusEditor.App -c Release -r "$rid" --self-contained -p:DebugType=none -o "$dir" -v q --nologo
    dotnet publish MobiusCli -c Release -r "$rid" --self-contained -p:DebugType=none -o "$dir" -v q --nologo
    find "$dir" -name '*.pdb' -delete
    cp LICENSE.txt "$dir/LICENSE.txt"
    python3 third-party-notices.py "$dir" > "$dir/THIRD-PARTY-NOTICES.txt"
    cp docs/co-op-missions.md "$dir/Making a co-op mission.txt"
    printf 'C&C Map Editor %s\nSource code: https://github.com/gibbo101/cnc-map-editor (GPL v3, see LICENSE.txt)\n' "$VERSION" > "$dir/VERSION.txt"
    BUILT="$work"
}

echo "== $VERSION for Windows =="
build win-x64
sed -i 's/$/\r/' "$BUILT/cnc-map-editor/Making a co-op mission.txt" "$BUILT/cnc-map-editor/VERSION.txt"
(cd "$BUILT" && zip -qr ../cnc-map-editor-windows-x64.zip cnc-map-editor)

echo "== $VERSION for Linux =="
build linux-x64
chmod +x "$BUILT/cnc-map-editor/cncmap-editor" "$BUILT/cnc-map-editor/cncmap"
tar -C "$BUILT" -czf "$OUT/cnc-map-editor-linux-x64.tar.gz" cnc-map-editor

find "$OUT" -mindepth 1 -path "$OUT/build.*" -delete
ls -lh "$OUT"
