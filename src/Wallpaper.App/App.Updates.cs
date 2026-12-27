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
    private string? _stagedVersion;
    private DateTime _lastUpdateCheck;

    // Checking, downloading, installing and discarding share files, so only one runs at a time.
    // Set and read on the UI thread only.
    private bool _updating;
    private CancellationTokenSource? _download;
    private bool _turnedOff;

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
            await UpdateExclusivelyAsync(() => CheckAsync(asked: false));
        }
    }

    /// <summary>
    /// Installs a downloaded update and restarts, if automatic updates are on and nothing is going on.
    /// Otherwise the next tick tries again, and the menu still offers to restart.
    /// </summary>
    private async Task RestartIfUpdatedAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_stagedVersion is null || _changes > 0 || _settingsWindow is not null || !_updates!.CanInstall || !AutoUpdateEnabled() ||
            _updates.Updater.HasFailed(_stagedVersion))
        {
            return;
        }

        Trace.TraceInformation("Restarting to update to " + _stagedVersion);
        await UpdateExclusivelyAsync(() => InstallAsync(desktop));
    }

    private Task OnUpdateClickedAsync(IClassicDesktopStyleApplicationLifetime desktop) => UpdateExclusivelyAsync(async () =>
    {
        // The label says what a click does: install what is downloaded, unless something newer is out.
        if (_stagedVersion is not null && (_newVersion is null || _newVersion == _stagedVersion))
        {
            await InstallAsync(desktop);
        }
        else if (_newVersion is null)
        {
            await CheckAsync(asked: true);
        }
        else if (!_updates!.CanInstall || _updates.Updater.HasFailed(_newVersion))
        {
            Open(new Uri(Updater.ReleasesPage));
        }
        else
        {
            await DownloadAsync(_newVersion);
        }
    });

    private async Task UpdateExclusivelyAsync(Func<Task> action)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        _turnedOff = false;

        // The item stays enabled throughout: macOS doesn't re-enable one in a menu that is already open.
        // Clicks meanwhile are ignored above, and the label says what is going on.
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_turnedOff)
        {
            // The user turned automatic updates off.
        }
        catch (Exception e)
        {
            // Being offline is normal. The next tick tries again.
            Trace.TraceError(e.ToString());
            _status.Header = e is SourceException ? e.Message : "Couldn't update the app";
        }
        finally
        {
            // Turned off while this ran: drop what is downloaded so it isn't installed on the next start.
            if (_turnedOff && !AutoUpdateEnabled())
            {
                DiscardDownload();
            }

            _updating = false;
            MarkUpdate();
        }
    }

    private async Task CheckAsync(bool asked)
    {
        var updater = _updates!.Updater;

        // Verifying hashes a large file, so keep it off the UI thread.
        if (asked)
        {
            _update.Header = "Checking for updates...";
        }

        _stagedVersion = await Task.Run(() => updater.Staged()?.Version);
        try
        {
            _newVersion = await updater.CheckAsync();
        }
        catch (Exception e) when (!asked)
        {
            Trace.TraceError(e.ToString());
            return;
        }

        if (_newVersion is null)
        {
            if (asked)
            {
                _status.Header = updater.IsRelease ? "You have the latest version" : "Builds from source don't update";
            }
        }
        else if (_newVersion != _stagedVersion && _updates.CanInstall && !updater.HasFailed(_newVersion) &&
            (asked || AutoUpdateEnabled()))
        {
            await DownloadAsync(_newVersion);
        }

        // Only a check that got through counts, so an offline start or a dropped download is retried.
        _lastUpdateCheck = DateTime.UtcNow;
    }

    private void DiscardDownload()
    {
        _updates!.Updater.Discard();
        _stagedVersion = null;
    }

    private async Task DownloadAsync(string version)
    {
        _update.Header = $"Downloading {version}...";
        using var cancellation = _download = new CancellationTokenSource();
        try
        {
            _stagedVersion = null;
            await _updates!.Updater.DownloadAsync(version, cancellation.Token);
            _stagedVersion = version;
        }
        finally
        {
            _download = null;
        }
    }

    private async Task InstallAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _update.Header = "Installing the update...";
        SetInstalling(true);
        if (!await Task.Run(_updates!.InstallStaged))
        {
            SetInstalling(false);
            _stagedVersion = null;
            _status.Header = "Couldn't install the update";
            return;
        }

        // The files of this copy have been replaced, so it has to exit even if the new one doesn't start.
        try
        {
            Program.ReleaseInstanceLock();
            _updates.Start();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
        }

        desktop.Shutdown();
    }

    // Not while installing: quitting to start a new version says nothing about that version.
    private void ConfirmThisVersion()
    {
        if (!_installing)
        {
            _updates!.Confirm();
        }
    }

    private void SetInstalling(bool installing)
    {
        _installing = installing;
        foreach (var item in _blockedWhileInstalling)
        {
            item.IsEnabled = !installing;
        }
    }

    private void MarkUpdate() =>
        _update.Header =
            _stagedVersion is not null && (_newVersion is null || _newVersion == _stagedVersion) ? $"Restart to update to {_stagedVersion}"
            : _newVersion is null ? "Check for updates"
            : _updates!.CanInstall && !_updates.Updater.HasFailed(_newVersion) ? $"Download version {_newVersion}"
            : $"Get version {_newVersion}";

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
            ApplyAutoUpdate(!settings.AutoUpdate);
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            _status.Header = "Couldn't change the update setting";
        }

        MarkAutoUpdate();
    }

    // Acts on a changed setting, wherever it was changed.
    private void ApplyAutoUpdate(bool enabled)
    {
        if (!enabled)
        {
            // Stop a download, and drop one already made so it isn't installed on the next start.
            _turnedOff = true;
            _download?.Cancel();
            if (!_updating)
            {
                DiscardDownload();
                MarkUpdate();
            }
        }
        else
        {
            _lastUpdateCheck = default;
            _ = CheckForUpdateDailyAsync();
        }

        MarkAutoUpdate();
    }
}
