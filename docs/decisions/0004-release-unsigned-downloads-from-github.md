---
status: "accepted"
date: 2026-12-26
decision-makers: Brian Sheridan
---

# Release unsigned, self-contained downloads on GitHub

## Context and Problem Statement

People need to install the app without the .NET SDK. How should it be packaged and published?

## Considered Options

* Self-contained zips on GitHub Releases, without developer signing
* Signed and notarized installers
* Framework-dependent zips

## Decision Outcome

Chosen option: "Self-contained zips on GitHub Releases, without developer signing": it costs nothing and needs no secrets. A tag `vYYYY.MM.DD` builds a single-file app for Windows and macOS (x64 and Arm), wraps the macOS one in an ad-hoc signed app bundle, and attaches the zips and their checksums to the release.

### Consequences

* Good, because installing needs no other software.
* Bad, because Windows and macOS warn about an unknown developer.
* Bad, because the downloads are large.
* Bad, because a checksum from the same release doesn't prove who built a download. Automatic updates have to take this into account.
