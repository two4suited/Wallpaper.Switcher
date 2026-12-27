---
status: "accepted"
date: 2026-12-26
decision-makers: Brian Sheridan
---

# Update from GitHub releases, verified with the project's own signature

## Context and Problem Statement

Installed copies should update themselves in the background. The downloads carry no developer signature (ADR 0004), so how does the app know a download is genuine?

## Considered Options

* A small updater that checks a signature made with the project's key
* The same, checking only the release's checksums
* An updater library such as Velopack
* Only linking to the release page

## Decision Outcome

Chosen option: "A small updater that checks a signature made with the project's key". The release workflow signs `SHA256SUMS` with an ECDSA P-256 key held in the `UPDATE_SIGNING_KEY` secret of the `release` environment, which only `v*` tags can use, and the app carries the public half. It installs an archive only if the signature is valid and the list names that exact file, which includes the version.

An update is downloaded in the background and installed when the app is idle, after which it restarts itself; otherwise on the next start, or from the menu. The new app is unpacked beside the old one and started with `--version` before they are swapped.

Velopack relies on operating system code signing, which these downloads don't have, and would replace the packaging.

### Consequences

* Good, because a swapped or added release file is rejected without the key.
* Good, because it needs only what .NET already includes.
* Good, because the previous version is kept until the new one has run for five minutes or been quit normally, and is put back if it keeps failing to start. On macOS the swap is a single step.
* Bad, because whoever can change the release workflow can use the key.
* Bad, because on Windows a power cut between the two renames of the swap leaves the old copy under another name, to be renamed by hand.
* Bad, because losing the key means installed copies must be updated by hand.
* Bad, because a copy somewhere it can't write to is only told about the new version.
