# Wallpaper.Switcher

A tray app that sets a new wallpaper of an interesting place every day, from the source you choose. Built with .NET and Avalonia for Windows and macOS.

## Run it

Needs the .NET 11 SDK.

```bash
dotnet run --project src/Wallpaper.App
```

The icon appears in the Windows tray or the Mac menu bar. The menu has **Next wallpaper**, **Save to favorites** (copies to `Pictures/Wallpaper.Switcher Favorites`), **Photo info**, **Source**, **Open settings file** and **Quit**.

The wallpaper changes daily. The app checks every 30 minutes, so it also catches up after sleep.

## Sources

| Source | Setup |
| --- | --- |
| Bing daily image (default) | None. The feed is unofficial. |
| Wikimedia Commons featured landscapes | None |
| National Park Service | Free key from [nps.gov](https://www.nps.gov/subjects/developer/get-started.htm), saved as `NpsApiKey` |
| NASA picture of the day | Works with the limited `DEMO_KEY`; your own key from [api.nasa.gov](https://api.nasa.gov/) goes in `NasaApiKey` |
| My photo folder | Put JPG or PNG files in `Pictures/Wallpaper.Switcher Photos`, or set `PhotoFolder` |

Keys stay in the local settings file. Never commit them.

On macOS, allow the request to control System Events the first time, or the wallpaper can't be changed. Only the Space you are viewing on each display is updated.

## Test

```bash
dotnet test
```

Design decisions are in [docs/decisions](docs/decisions). The photos belong to their owners; the menu shows the credit.
