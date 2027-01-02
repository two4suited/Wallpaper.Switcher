using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls.ApplicationLifetimes;
using Wallpaper.App.Platform;
using Wallpaper.Core;

namespace Wallpaper.App;

public sealed partial class App
{
    private SettingsWindow? _settingsWindow;

    // What the open window was last saved or opened with, to tell what the user changed since.
    private Settings _shownSettings = new();

    /// <summary>Opens the window, or brings it forward. It can say why it needs attention.</summary>
    private void OpenSettings(string? why = null)
    {
        try
        {
            if (why is not null)
            {
                // Reopen, so the window shows what was asked for.
                _settingsWindow?.Close();
            }

            if (_settingsWindow is null)
            {
                Settings shown;
                string? notice = null;
                try
                {
                    shown = Settings.Load(_service!.SettingsPath);
                }
                catch (JsonException)
                {
                    shown = new Settings();
                    notice = "The saved settings can't be read. Saving replaces them; a copy is kept as settings.json.bak.";
                }

                _shownSettings = shown;
                var view = new SettingsView(shown, [.. _service!.Sources.Select(s => (s.Id, s.Name))],
                    _startup.IsEnabled, _updates!.CanInstall, why ?? notice);
                var startedAtLogin = view.StartAtLogin;
                _settingsWindow = new SettingsWindow(view, (edited, startAtLogin) =>
                    SaveSettingsAsync(edited, startAtLogin == startedAtLogin ? null : startAtLogin),
                    new PictureActions(
                        (days, favorites) => _service!.FindCleanupAsync(days, favorites),
                        async cleanup =>
                        {
                            var deleted = await _service!.DeleteAsync(cleanup);
                            MarkPrevious();
                            return deleted;
                        },
                        OpenFavorites,
                        () => _service!.ClearHiddenAsync()),
                    MacUninstall.Bundle is null ? null : Uninstall);
                _settingsWindow.Closed += (_, _) => _settingsWindow = null;
                _settingsWindow.Show();
            }

            // A menu bar app isn't the active one, so ask for the window to come forward.
            _settingsWindow.Activate();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            Say("Couldn't open the settings");
        }
    }

    // Returns what went wrong, for the window to show, or null once the app is on its way out.
    private string? Uninstall()
    {
        if (_installing)
        {
            return "Wait for the update to finish.";
        }

        try
        {
            // Nothing may change the wallpaper or the app from here on.
            _timer?.Stop();
            _download?.Cancel();
            MacUninstall.Run(_startup);
        }
        catch (Exception e)
        {
            _timer?.Start();
            Trace.TraceError(e.ToString());
            return e is SourceException ? e.Message : "Couldn't uninstall the app.";
        }

        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        return null;
    }

    private void OpenFavorites()
    {
        try
        {
            Directory.CreateDirectory(_service!.FavoritesFolder);
            var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "explorer.exe" : "/usr/bin/open")
            {
                ArgumentList = { _service.FavoritesFolder },
            };
            Process.Start(start)?.Dispose();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            Say("Couldn't open the favorites folder");
        }
    }

    /// <summary>Saves what changed. Returns what went wrong, for the window to show, or null.</summary>
    private async Task<string?> SaveSettingsAsync(Settings edited, bool? startAtLogin)
    {
        try
        {
            if (SettingsForm.Problem(edited) is { } problem)
            {
                return problem;
            }

            var shown = _shownSettings;
            var (before, after) = await _service!.UpdateSettingsAsync(current => SettingsForm.Merge(current, shown, edited));
            _shownSettings = edited;

            // Act on what was saved first, so a failure to change start at login can't skip it.
            if (before.AutoUpdate != after.AutoUpdate)
            {
                ApplyAutoUpdate(after.AutoUpdate);
            }

            // Show the result without making the window wait for a download.
            var newFolder = after.SourceIds is ["folder"] && before.PhotoFolder != after.PhotoFolder && !after.KeepPicture;
            var resize = before.FillScreen != after.FillScreen || before.PicturePerDisplay != after.PicturePerDisplay;
            _ = RunAsync(async s =>
            {
                // First, so it isn't lost if fetching a new picture fails; and a failure here doesn't stop the fetch.
                try
                {
                    if (resize)
                    {
                        await s.ReapplyAsync();
                    }
                }
                finally
                {
                    await (newFolder ? s.NextAsync() : s.RefreshAsync());
                }
            });

            if (startAtLogin == true)
            {
                _startup.Enable(StartupRegistrations.CurrentCommand());
            }
            else if (startAtLogin == false)
            {
                _startup.Disable();
            }

            MarkStartAtLogin();
            return null;
        }
        catch (SourceException e)
        {
            return e.Message;
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            return "Couldn't save the settings.";
        }
    }
}
