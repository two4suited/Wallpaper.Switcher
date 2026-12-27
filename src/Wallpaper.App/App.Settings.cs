using System.Diagnostics;
using System.Text.Json;
using Wallpaper.App.Platform;
using Wallpaper.Core;

namespace Wallpaper.App;

public sealed partial class App
{
    private SettingsWindow? _settingsWindow;

    private void OpenSettings()
    {
        try
        {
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

                var view = new SettingsView(shown, [.. _service!.Sources.Select(s => (s.Id, s.Name))],
                    _startup.IsEnabled, _updates!.CanInstall, notice);
                var startedAtLogin = view.StartAtLogin;
                _settingsWindow = new SettingsWindow(view, (edited, startAtLogin) =>
                    SaveSettingsAsync(shown, edited, startAtLogin == startedAtLogin ? null : startAtLogin));
                _settingsWindow.Closed += (_, _) => _settingsWindow = null;
                _settingsWindow.Show();
            }

            // A menu bar app isn't the active one, so ask for the window to come forward.
            _settingsWindow.Activate();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            _status.Header = "Couldn't open the settings";
        }
    }

    /// <summary>Saves what changed. Returns what went wrong, for the window to show, or null.</summary>
    private async Task<string?> SaveSettingsAsync(Settings shown, Settings edited, bool? startAtLogin)
    {
        try
        {
            if (SettingsForm.Problem(edited) is { } problem)
            {
                return problem;
            }

            var (before, after) = await _service!.UpdateSettingsAsync(current => SettingsForm.Merge(current, shown, edited));

            if (startAtLogin == true)
            {
                _startup.Enable(StartupRegistrations.CurrentCommand());
            }
            else if (startAtLogin == false)
            {
                _startup.Disable();
            }

            MarkStartAtLogin();
            MarkSource();
            if (before.AutoUpdate != after.AutoUpdate)
            {
                ApplyAutoUpdate(after.AutoUpdate);
            }

            // Show the result without making the window wait for a download.
            var newFolder = after.Source == "folder" && before.PhotoFolder != after.PhotoFolder;
            _ = RunAsync(s => newFolder ? s.NextAsync() : s.RefreshAsync());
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
