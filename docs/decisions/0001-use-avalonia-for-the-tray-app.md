---
status: "accepted"
date: 2026-12-26
decision-makers: Brian Sheridan
---

# Use Avalonia for the wallpaper tray app

## Context and Problem Statement

The app fetches a new wallpaper of an interesting place every day, similar to Bing Wallpaper. It is to be written in .NET and run from the tray. Which .NET UI framework should it use?

## Decision Drivers

* Tray icon and menu support
* Ability to run on macOS as well as Windows
* Little code and few dependencies for a small app

## Considered Options

* Avalonia
* Windows Forms
* WPF
* WinUI 3
* Uno Platform
* .NET MAUI

## Decision Outcome

Chosen option: "Avalonia", because it has a built-in `TrayIcon` control that covers Windows and macOS from one codebase.

### Consequences

* Good, because choosing an operating system can wait.
* Good, because the tray icon needs no extra library.
* Bad, because setting the wallpaper still needs separate code for each operating system.
* Bad, because tray clicks differ: on macOS a click opens the menu, while on Windows the menu opens on right-click.

## Pros and Cons of the Options

### Avalonia

* Good, because `TrayIcon` is built in and works on Windows, macOS and some Linux distributions.
* Bad, because it is a third-party framework to learn and keep up to date.

### Windows Forms

* Good, because `NotifyIcon` is built in and it is the simplest route on Windows.
* Bad, because it runs only on Windows.

### WPF

* Good, because it allows a richer UI than Windows Forms.
* Bad, because it runs only on Windows and has no tray control of its own; it needs Windows Forms' `NotifyIcon` or a library such as H.NotifyIcon.

### WinUI 3

* Good, because it is a newer Windows UI framework.
* Bad, because it runs only on Windows and the tray needs a library or native interop.

### Uno Platform

* Good, because it is cross-platform.
* Bad, because the tray needs a library (H.NotifyIcon) aimed mainly at Windows.

### .NET MAUI

* Good, because it is Microsoft's cross-platform framework.
* Bad, because it has no built-in tray icon.

## More Information

* [Avalonia TrayIcon reference](https://docs.avaloniaui.net/docs/reference/controls/tray-icon)
