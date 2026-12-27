using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Wallpaper.App.Platform;
using Wallpaper.Core;
using Wallpaper.Core.Updates;

namespace Wallpaper.App;

public sealed partial class App
{
    private const string AutoUpdateText = "Update automatically";

    private readonly NativeMenuItem _update = new() { Header = "Check for updates" };
    private readonly NativeMenuItem _autoUpdate = new() { Header = AutoUpdateText };
    private Updates? _updates;
    private string? _newVersion;
    private DateTime _lastUpdateCheck;
    private bool _updating;

    private void SetUpUpdates(HttpClient http, IClassicDesktopStyleApplicationLifetime desktop)
    {
        _updates = new Updates(http);
        _update.Click += async (_, _) => await OnUpdateClickedAsync(desktop);
        _autoUpdate.Click += (_, _) => ToggleAutoUpdate();
        _autoUpdate.IsVisible = _updates.CanInstall;
        MarkAutoUpdate();
    }

    /// <summary>Checks once a day, and downloads in the background if that is turned on.</summary>
    private async Task CheckForUpdateDailyAsync()
    {
        if (DateTime.UtcNow - _lastUpdateCheck >= TimeSpan.FromDays(1))
        {
            await UpdateAsync(download: AutoUpdateEnabled(), asked: false);
        }
    }

    private async Task OnUpdateClickedAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_newVersion is null)
        {
            await UpdateAsync(download: true, asked: true);
        }
        else if (!_updates!.CanInstall)
        {
            Open(new Uri(Updater.ReleasesPage));
        }
        else if (_updates.Updater.Staged() is null)
        {
            await UpdateAsync(download: true, asked: true);
        }
        else if (await Task.Run(_updates.InstallStaged))
        {
            Program.ReleaseInstanceLock();
            _updates.Start();
            desktop.Shutdown();
        }
        else
        {
            _newVersion = null;
            _update.Header = "Check for updates";
            _status.Header = "Couldn't install the update";
        }
    }

    private async Task UpdateAsync(bool download, bool asked)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            _lastUpdateCheck = DateTime.UtcNow;
            _newVersion = await _updates!.Updater.CheckAsync();
            if (_newVersion is null)
            {
                _update.Header = "Check for updates";
                if (asked)
                {
                    _status.Header = _updates.Updater.IsRelease ? "You have the latest version" : "Builds from source don't update";
                }

                return;
            }

            if (!_updates.CanInstall)
            {
                _update.Header = $"Get version {_newVersion}";
                return;
            }

            _update.Header = $"Download version {_newVersion}";
            if (download)
            {
                _update.Header = $"Downloading {_newVersion}...";
                await _updates.Updater.DownloadAsync(_newVersion);
                _update.Header = $"Restart to update to {_newVersion}";
            }
        }
        catch (Exception e)
        {
            // Being offline is normal; only say so when the user asked.
            Trace.TraceError(e.ToString());
            _update.Header = _newVersion is null ? "Check for updates" : $"Download version {_newVersion}";
            if (asked)
            {
                _status.Header = e is SourceException ? e.Message : "Couldn't check for updates";
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private bool AutoUpdateEnabled()
    {
        try
        {
            return Settings.Load(_service!.SettingsPath).AutoUpdate;
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            return false;
        }
    }

    private void MarkAutoUpdate() => _autoUpdate.Header = (AutoUpdateEnabled() ? "\u2713 " : "") + AutoUpdateText;

    private void ToggleAutoUpdate()
    {
        try
        {
            var settings = Settings.Load(_service!.SettingsPath);
            (settings with { AutoUpdate = !settings.AutoUpdate }).Save(_service.SettingsPath);
            if (settings.AutoUpdate && !_updating)
            {
                _updates!.Updater.Discard();
                _update.Header = _newVersion is null ? "Check for updates" : $"Download version {_newVersion}";
            }
            else
            {
                _lastUpdateCheck = default;
                _ = CheckForUpdateDailyAsync();
            }
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            _status.Header = "Couldn't change the update setting";
        }

        MarkAutoUpdate();
    }
}
