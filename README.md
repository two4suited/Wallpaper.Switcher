# Wallpaper.Switcher

A tray app that sets a new wallpaper of an interesting place every day, or as often as you choose, from the sources you choose. Built with .NET and Avalonia for Windows and macOS.

## Install

Download the installer for your computer from the [latest release](https://github.com/two4suited/Wallpaper.Switcher/releases/latest). The file names end in:

| Computer | Installer |
| --- | --- |
| Windows (Intel or AMD) | `win-x64-setup.exe` |
| Windows on Arm | `win-arm64-setup.exe` |
| Mac with Apple silicon | `osx-arm64.dmg` |
| Mac with Intel | `osx-x64.dmg` |

Macs need macOS 14 or later. The downloads include .NET, and they are not signed by a registered developer, so each system warns you the first time. `SHA256SUMS` lists their checksums.

- **Windows:** run the setup program. If SmartScreen stops it, choose **More info**, then **Run anyway**. It installs for you only, needs no administrator, and adds **Wallpaper Switcher** to the Start menu. If you already run a copy you unzipped yourself, quit and delete it first, then turn **Start at login** on again.
- **macOS:** open the disk image and drag **Wallpaper Switcher** to Applications. If your account isn't an administrator, drag it to an Applications folder in your home folder instead (create it if needed), so the app can update and uninstall itself. Open it from there, then allow it under **System Settings > Privacy & Security** with **Open Anyway**.

Then choose **Start at login** from the menu if you want it. The menu also shows the version.

The zips on the release are what the app updates itself from. You can also install from one by unzipping it into a folder you can write to.

### Uninstall

- **Windows:** uninstall **Wallpaper Switcher** under **Settings > Apps**. This also turns off starting at login. The version listed there is the one you installed, even after the app has updated itself.
- **macOS:** choose **Uninstall...** at the bottom of the app's **Settings...**. This turns off starting at login and moves the app to the Trash. If you drag the app to the Trash yourself, turn off **Start at login** first.

Your settings, downloaded pictures and favorites are kept.

### Updates

The app checks for a new release once a day. With **Update automatically** ticked (the default), it downloads it in the background, then installs it and restarts itself once nothing else is going on. **Restart to update** in the menu does it at once. Turn that off to download only when you choose from the menu. Settings and **Start at login** are kept.

A download is installed only if it is signed with this project's key. A new version that fails to stay running three times in a row is replaced by the previous one. If an update is cut off by a crash or power loss and the app is missing, rename the copy ending in `.update-old` back to its original name. If the app is somewhere it can't write to, the menu links to the release page instead. To update by hand, quit the app and replace it.

## Run from source

Needs the .NET 11 SDK.

```bash
dotnet run --project src/Wallpaper.App
```

The icon appears in the Windows tray or the Mac menu bar. The menu has **Next wallpaper**, **Previous wallpaper**, **Keep this picture**, **Don't show this again**, **Save to favorites** (copies to `Pictures/Wallpaper.Switcher Favorites`), **Read more about this picture**, **Settings...**, **Start at login** and **Quit**. Only one copy runs at a time.

The wallpaper changes daily unless you choose otherwise (see [How often it changes](#how-often-it-changes)). It also sets the current picture again when a display is connected or changed, after sleep, and on macOS when you switch to another Space. This replaces a wallpaper you set by hand while the app is running.

**Previous wallpaper** goes back to the picture shown before this one, from whichever source, with its title, credit, description and link. Choose it again to go further back. Going back is one way: there is no forward, and **Next wallpaper** picks a picture as usual instead of returning to the one you left. It is greyed out when no earlier picture is left, for example after the downloads have been deleted. The picture you go back to stays for the interval you chose (at every day, the rest of the day), unless you press **Next wallpaper** or change the sources.

Tick **Keep this picture** to stop scheduled changes. The picture stays, also after a restart, and is never cleaned up while it is on screen. **Next wallpaper** still changes it, and the new picture is then the one kept. **Previous wallpaper** works too, and the picture you go back to is then the one kept. Changing the sources or the photo folder in Settings doesn't change a kept picture until you choose **Next wallpaper** or untick it. Untick it and changes resume on schedule; one already due happens at the next check, within 30 minutes. If the kept download is deleted by hand, the next scheduled change replaces it once, and the replacement is then kept.

### A different picture on each display

Tick **Show a different picture on each display** in Settings. It is off by default, and then every display shows the same picture. It needs Windows 8 or later, or macOS.

- One change fills every display from the source whose turn it is, so it is asked once. A daily source gives its newest picture you haven't seen to the first display and earlier days to the others. If a source has too few pictures, the other chosen sources fill in; if they can't either, pictures repeat. With an interval shorter than a day, a daily source's turn uses only its newest picture and the next sources fill the other displays.
- The menu lists the title and credit of each picture, in display order (the main display first). Open a title for its description and for **Save to favorites**, **Read more about this picture** and **Don't show this again**. The last replaces that picture only.
- **Next wallpaper** and scheduled changes change them all. **Previous wallpaper** restores the earlier set, and **Keep this picture** keeps every picture. Going back to a time with fewer displays fills the others with new pictures.
- A display you connect gets a picture of its own. If you disconnect one, its picture is held until the next change, so it returns if the display does. Pictures follow the order of the displays, so removing one can move the others.
- None of these pictures is cleaned up while it is held. Up to 8 displays get their own.

### How often it changes

**Change the wallpaper** in Settings offers every hour, every 3 hours, every day (the default) and every week. The app checks every 30 minutes, so a change can be up to half an hour late, and one that came due while the computer slept happens within half an hour of waking. Daily and weekly count calendar days, as does any other number of a day or more typed into the settings file, rounded up to whole days. **Next wallpaper** changes it at once and starts the interval again.

Sources that publish a picture of the day (Bing, Wikimedia picture of the day and NASA) have nothing new to offer more often than that:

- With one of them chosen alone, hourly and every 3 hours behave like daily: the wallpaper changes when a new picture is published. Weekly changes it once a week.
- With several sources and an interval shorter than a day, each daily source gets at most one turn a day, and only with its newest picture, if you haven't seen or hidden it. Until that is published, its turns go to the other sources. If only daily sources are chosen, the picture stays until one of them publishes a new one. A picture you hide, or one from a source you have unticked, is replaced the same way: a daily source that has had its turn, or has nothing new, is used only when no other source can replace it. With a picture on each display, hiding one of several may bring an earlier day from the same source.

Short intervals download more: hourly with pool sources fetches about 24 pictures a day, around 168 over the 7 days they are kept by default, and never more than 200 are stored.

## Run in the background

`dotnet run` keeps a terminal open. To run without one, publish the app to a folder that will stay put. Quit the app before publishing over it.

Windows, in PowerShell (use `win-arm64` on Arm):

```powershell
dotnet publish src/Wallpaper.App -c Release -r win-x64 --self-contained -o "$env:LOCALAPPDATA\Programs\Wallpaper.Switcher"
& "$env:LOCALAPPDATA\Programs\Wallpaper.Switcher\WallpaperSwitcher.exe"
```

macOS (use `osx-x64` on an Intel Mac):

```bash
dotnet publish src/Wallpaper.App -c Release -r osx-arm64 --self-contained -o "$HOME/Applications/Wallpaper.Switcher"
nohup "$HOME/Applications/Wallpaper.Switcher/WallpaperSwitcher" >/dev/null 2>&1 &
```

Double-clicking the Mac file opens a Terminal window; starting at login does not.

Then choose **Start at login** from the menu of the published copy. It is off by default and registers the copy that is running, so do not enable it from a `dotnet run` build, which lives in the build output. If you move the app, turn it off and on again.

- Windows adds a `Wallpaper.Switcher` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. If you disable it in Task Manager, the menu still shows it as on; enable it there again.
- macOS writes `~/Library/LaunchAgents/com.github.two4suited.wallpaper-switcher.plist`, which takes effect at the next login. If you switch it off in System Settings under Login Items, the menu still shows it as on; switch it back on there.

Turn it off before deleting a published copy.

## Sources

| Source | Setup |
| --- | --- |
| Bing daily image (default) | None. The feed is unofficial. |
| Wikimedia Commons featured landscapes | None |
| Wikimedia Commons picture of the day | None. Not always a place. |
| Earth from the space station | None. Crew photos from NASA's image library. |
| ESO picture of the week | None. Observatories and the sky, CC BY 4.0. |
| National Park Service | Free key from [nps.gov](https://www.nps.gov/subjects/developer/get-started.htm), entered in Settings once this source is ticked |
| NASA picture of the day | None. Reads NASA's Astronomy Picture of the Day feed. |
| My photo folder | Put JPG or PNG files in `Pictures/Wallpaper.Switcher Photos`, or choose a folder in Settings |

You can tick more than one source in Settings. They take turns, one picture each time the wallpaper changes, **Next wallpaper** moves to the next one, and one that isn't working is skipped. A daily source shows its newest picture you haven't seen when its turn comes.

**Settings...** in the menu sets the sources, how often the wallpaper changes, the picture size, the National Park Service key, your photo folder, starting at login and automatic updates. The key is saved in a settings file on your computer, not encrypted, and is sent only to the Park Service.

**Don't show this again** in the menu hides the picture on screen and moves to another. Like **Next wallpaper**, it works while a picture is kept, and the new one is then kept. **Previous wallpaper** passes over hidden pictures. If moving on fails, it is tried again at every check, whatever the interval. A hidden picture is never chosen again, even after a restart, until you choose **Show hidden pictures again** in Settings, which clears the whole list. Nothing is deleted: a picture in your photo folder stays where it is, and is remembered by its path, so moving or renaming it brings it back. A picture that a source publishes again on a later date, or the same image from two sources, counts as new. If a source has only hidden pictures left, another chosen source takes its turn; with none, the current wallpaper stays and the menu says why. The list is kept in `hidden.json`, beside the settings file.

If something doesn't work, `log.txt` records what happened. It is in `~/Library/Application Support/Wallpaper.Switcher` on macOS and `%LOCALAPPDATA%\Wallpaper.Switcher` on Windows.

The menu shows a short description of the picture where the source has one (Bing doesn't). Online pictures smaller than 1920×1080 are passed over, and ones of at least 2560×1440 are preferred. Your own folder isn't filtered.

**Settings...** also manages downloaded pictures. Those not shown for 7 days are deleted automatically; choose 30 days, or keep them. **Delete now** removes all but the current one, or the older ones, after asking. Even when you keep them, only the newest 200 downloads are stored. On macOS, another Space may still be showing a deleted picture until you switch to it. Favorites are kept unless you tick **Delete saved favorites too**, and your photo folder is never touched.

If a source is down, the current wallpaper stays and the app tries again every 30 minutes. With one source chosen it does not switch to another; with several, the next one is used.

By default the whole picture is fitted to the screen, with black bars where its shape differs. On a wide screen you may prefer **Fill the screen** under **Picture size** in Settings, which covers the screen and crops the edges. On macOS, only the Space you are viewing on each display can be updated, so another Space shows its old picture until you switch to it with the app running, and Mission Control may show the old one before then.

## Release

Releases are named by date. From an up-to-date `main`:

```bash
git tag vYYYY.MM.DD
git push origin vYYYY.MM.DD
```

Add `.2`, `.3` and so on for later releases on the same day. The [release workflow](.github/workflows/release.yml) builds the zips and installers and publishes the GitHub Release with them attached.

Releases are signed. Once, the repository owner runs this to create the key, then commits the public key it writes:

```bash
./packaging/create-signing-key.sh
```

## Test

```bash
dotnet test
```

Design decisions are in [docs/decisions](docs/decisions). The photos belong to their owners; the menu shows the credit.
