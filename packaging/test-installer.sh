#!/usr/bin/env bash
# Installs and uninstalls what package.sh built: test-installer.sh <runtime id> <version> <folder>
# It changes the current user's account, so it is meant for a throwaway CI machine.
set -euo pipefail

rid=$1
version=$2
folder=$(cd "$3" && pwd)
[[ ${CI:-} == true ]] || { echo "Only run this on a CI machine." >&2; exit 1; }

fail() { echo "::error::$1"; exit 1; }

if [[ $rid == win-* ]]; then
  export MSYS_NO_PATHCONV=1
  app="$(cygpath -u "$LOCALAPPDATA")/Programs/Wallpaper.Switcher"
  exe="$app/WallpaperSwitcher.exe"
  shortcut="$(cygpath -u "$APPDATA")/Microsoft/Windows/Start Menu/Programs/Wallpaper Switcher.lnk"
  run='HKCU\Software\Microsoft\Windows\CurrentVersion\Run'

  "$folder/WallpaperSwitcher-$version-$rid-setup.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
  [[ $("$exe" --version | tr -d '\r') == "$version" ]] || fail "The installed app doesn't start."
  [[ -f $shortcut ]] || fail "There is no Start menu entry."

  # Installing over a running copy, then uninstalling one, is the usual case for a tray app.
  running() { tasklist /FI "IMAGENAME eq WallpaperSwitcher.exe" | grep -q WallpaperSwitcher; }
  start() {
    "$exe" >/dev/null 2>&1 &
    sleep 10
    running || fail "The installed app didn't stay running."
  }
  start
  "$folder/WallpaperSwitcher-$version-$rid-setup.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
  if running; then fail "Installing over a running app didn't stop it."; fi
  [[ $("$exe" --version | tr -d '\r') == "$version" ]] || fail "Installing over a running app broke it."
  start

  reg add "$run" /v Wallpaper.Switcher /d "$(cygpath -w "$exe")" /f >/dev/null
  "$app/unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
  # The uninstaller carries on from a copy of itself, so wait for it.
  for _ in {1..60}; do
    [[ -e $app ]] || break
    sleep 1
  done
  [[ ! -e $app ]] || fail "Uninstalling left files behind."
  if running; then fail "Uninstalling left the app running."; fi
  [[ ! -e $shortcut ]] || fail "Uninstalling left the Start menu entry."
  if reg query "$run" /v Wallpaper.Switcher >/dev/null 2>&1; then
    fail "Uninstalling left the start-at-login entry."
  fi
else
  work=$(mktemp -d)
  trap 'hdiutil detach -quiet "$work/image" 2>/dev/null || true; rm -rf "$work"' EXIT
  mkdir -p "$work/image" "$work/Applications" "$work/home/Library/LaunchAgents"

  hdiutil attach -quiet -nobrowse -readonly -mountpoint "$work/image" "$folder/WallpaperSwitcher-$version-$rid.dmg"
  [[ $(readlink "$work/image/Applications") == /Applications ]] || fail "There is no Applications shortcut."
  ditto "$work/image/Wallpaper Switcher.app" "$work/Applications/Wallpaper Switcher.app"
  hdiutil detach -quiet "$work/image"

  app="$work/Applications/Wallpaper Switcher.app"
  exe="$app/Contents/MacOS/WallpaperSwitcher"
  codesign --verify --strict "$app"
  [[ $("$exe" --version) == "$version" ]] || fail "The installed app doesn't start."

  # A home of its own, so the app's settings and login entry are the ones made here.
  agent="$work/home/Library/LaunchAgents/com.github.two4suited.wallpaper-switcher.plist"
  touch "$agent"
  HOME="$work/home" "$exe" --uninstall
  [[ ! -e $agent ]] || fail "Uninstalling left the start-at-login entry."
  # The app is moved once it has exited.
  for _ in {1..60}; do
    [[ -e $app ]] || break
    sleep 1
  done
  [[ ! -e $app ]] || fail "Uninstalling left the app."
fi
echo "Installed and uninstalled version $version."
