---
status: "accepted"
date: 2027-01-01
decision-makers: Brian Sheridan
---

# Set a picture per display with IDesktopWallpaper on Windows

## Context and Problem Statement

The app sets the Windows wallpaper with `SystemParametersInfo`, which takes one picture for the whole desktop. Which API should set a different picture on each display?

## Considered Options

* The `IDesktopWallpaper` COM interface
* `SystemParametersInfo` with one spanned image, composed by the app from several pictures
* Writing the per-monitor values in the registry

## Decision Outcome

Chosen: `IDesktopWallpaper`. It is the documented way to set one monitor's wallpaper (Windows 8 and later), and it needs no image processing.

* It is used only when there are at least two pictures to show. One picture is still set with `SystemParametersInfo`, so with the option off nothing changes.
* Monitors that `GetMonitorRECT` doesn't report as attached are skipped, and duplicated ones count once. The main monitor comes first, then left to right.
* Fit and fill are set with `SetPosition`, which applies to every monitor.

On macOS the existing AppKit script already sets each screen separately; it now gives each its own file, in the order of `NSScreen.screens`.

Pictures go to displays by position in that order, not by a saved display identifier. This keeps the saved state to a list, at the cost that removing a display can move pictures between the others.

### Consequences

* Good, because each display is sized by Windows itself, and changes to the display layout need no new image.
* Bad, because the COM interface is declared by hand and rules out trimming the Windows build without further work.
* Bad, because it hasn't been possible to check with automated tests; it needs a Windows computer with two displays.
