---
status: "accepted"
date: 2027-01-01
decision-makers: Brian Sheridan
---

# Install with an Inno Setup program on Windows and a disk image on macOS

## Context and Problem Statement

Installing meant unzipping the app and putting it somewhere by hand ([ADR 0004](0004-release-unsigned-downloads-from-github.md)). What should the installers be, given that the app updates itself from signed zips ([ADR 0005](0005-update-from-signed-github-releases.md)) and has no developer signature?

## Considered Options

* Windows: Inno Setup, installing for the current user
* Windows: a WiX (MSI) or MSIX package
* Windows and macOS: Velopack
* macOS: a disk image with the app to drag to Applications
* macOS: an installer package (.pkg)

## Decision Outcome

Chosen: an Inno Setup program on Windows and a disk image on macOS.

* Inno Setup installs into `%LOCALAPPDATA%\Programs`, where the app can still replace itself. An MSI tracks the files it installed, which self-update changes, and MSIX has to be signed.
* Velopack would replace the update mechanism that ADR 0005 chose.
* A dragged app belongs to the user, so it can replace itself. A package installs files owned by the system.

A dragged app has no uninstaller, so the app has **Uninstall...** in Settings, which turns off starting at login and moves the app to the Trash. The Windows uninstaller removes the start-at-login entry itself.

### Consequences

* Good, because installing and uninstalling need no administrator on Windows, or on a Mac administrator's account. Other Mac users install into their own Applications folder.
* Good, because the zips and self-update are unchanged. The installers are added to the signed checksums.
* Bad, because Windows keeps showing the installed version after a self-update.
* Bad, because dragging the Mac app to the Trash leaves its login entry, which then starts nothing.
* Bad, because the release workflow depends on Inno Setup being on the Windows runner or in Chocolatey.
