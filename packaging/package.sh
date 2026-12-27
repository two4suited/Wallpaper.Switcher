#!/usr/bin/env bash
# Builds one download: package.sh <runtime id> <version> <output folder>
# Windows archives need 7z; macOS archives must be built on macOS.
set -euo pipefail

rid=$1
version=$2
output=$3
root=$(cd "$(dirname "$0")/.." && pwd)
mkdir -p "$output"
output=$(cd "$output" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

dotnet publish "$root/src/Wallpaper.App" --configuration Release --runtime "$rid" --self-contained \
  -p:Version="$version" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none --output "$work/publish"

# Native packages ship their own large debug symbols, which DebugType doesn't cover.
rm -f "$work/publish"/*.pdb

name="WallpaperSwitcher-$version-$rid.zip"
case $rid in
  win-*)
    (cd "$work/publish" && 7z a -tzip "$output/$name" . >/dev/null)
    ;;
  osx-*)
    app="$work/Wallpaper Switcher.app"
    mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
    cp "$root/packaging/AppIcon.icns" "$app/Contents/Resources/"
    cp -R "$work/publish/." "$app/Contents/MacOS/"
    sed "s/@VERSION@/$version/g" "$root/packaging/Info.plist" > "$app/Contents/Info.plist"
    # Ad-hoc only: enough for the app to run, not enough to satisfy Gatekeeper.
    codesign --force --sign - "$app"
    codesign --verify --strict "$app"
    ditto -c -k --keepParent "$app" "$output/$name"
    ;;
  *)
    echo "Unsupported runtime: $rid" >&2
    exit 1
    ;;
esac
