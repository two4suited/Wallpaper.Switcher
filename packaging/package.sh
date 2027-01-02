#!/usr/bin/env bash
# Builds one runtime's downloads, a zip and an installer: package.sh <runtime id> <version> <output folder>
# Windows needs 7z and Inno Setup 6.3 or later; macOS downloads must be built on macOS.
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
    iscc=$(command -v iscc || echo "/c/Program Files (x86)/Inno Setup 6/ISCC.exe")
    arch=x64compatible
    [[ $rid == win-arm64 ]] && arch=arm64
    # Stops Git Bash rewriting the /D switches as paths.
    MSYS_NO_PATHCONV=1 "$iscc" /Qp "/DVersion=$version" "/DArch=$arch" \
      "/DSource=$(cygpath -w "$work/publish")" "/DOutput=$(cygpath -w "$output")" \
      "/DName=WallpaperSwitcher-$version-$rid-setup" "$(cygpath -w "$root/packaging/installer.iss")"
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
    # The disk image holds the app beside a shortcut to drag it to.
    mkdir "$work/image"
    ditto "$app" "$work/image/Wallpaper Switcher.app"
    ln -s /Applications "$work/image/Applications"
    # hdiutil now and then reports a busy resource on CI runners.
    for attempt in 1 2 3; do
      hdiutil create -quiet -ov -format UDZO -volname "Wallpaper Switcher" -srcfolder "$work/image" \
        "$output/WallpaperSwitcher-$version-$rid.dmg" && break
      [[ $attempt == 3 ]] && exit 1
      sleep 5
    done
    ;;
  *)
    echo "Unsupported runtime: $rid" >&2
    exit 1
    ;;
esac
