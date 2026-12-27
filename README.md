# Wallpaper.Switcher

A tray app that sets a new wallpaper of an interesting place every day, using Bing's daily image. Built with .NET and Avalonia for Windows and macOS.

## Run it

Needs the .NET 11 SDK.

```bash
dotnet run --project src/Wallpaper.App
```

The icon appears in the Windows tray or the Mac menu bar. The menu has **Next wallpaper** (steps back through recent days), **Save to favorites** (copies to `Pictures/Wallpaper.Switcher Favorites`), **Photo info** and **Quit**.

It checks for a new image every 30 minutes.

On macOS, allow the request to control System Events the first time, or the wallpaper can't be changed. Only the Space you are viewing on each display is updated.

## Test

```bash
dotnet test
```

Design decisions are in [docs/decisions](docs/decisions). Bing's image feed is unofficial and could change. The photos belong to their owners; see Photo info.
