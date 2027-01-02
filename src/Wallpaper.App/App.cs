using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Wallpaper.App.Platform;
using Wallpaper.Core;
using Wallpaper.Core.Startup;

namespace Wallpaper.App;

public sealed partial class App : Application
{
    private const string StartAtLoginText = "Start at login";
    private const string KeepPictureText = "Keep this picture";

    private readonly NativeMenuItem _status = new() { Header = "Starting...", IsEnabled = false };
    private readonly NativeMenuItem _hide = new() { Header = "Don't show this again", IsEnabled = false };
    private readonly NativeMenuItem _info = new() { Header = "Read more about this picture", IsEnabled = false };
    private readonly NativeMenuItem[] _description =
        [.. Enumerable.Range(0, 4).Select(_ => new NativeMenuItem { IsEnabled = false, IsVisible = false })];
    private readonly NativeMenuItem _credit = new() { Header = "", IsEnabled = false, IsVisible = false };
    private readonly NativeMenuItem _favorite = new() { Header = "Save to favorites" };
    private readonly NativeMenuItem _startAtLogin = new() { Header = StartAtLoginText };
    private readonly NativeMenuItem _previous = new() { Header = "Previous wallpaper", IsEnabled = false };
    private readonly NativeMenuItem _keep = new() { Header = KeepPictureText };
    private readonly IStartupRegistration _startup = StartupRegistrations.ForCurrentPlatform();
    private WallpaperService? _service;
    private DispatcherTimer? _timer;
    private int _changes;

    // While an update is installed the app is about to exit, so nothing new may start.
    private bool _installing;
    private readonly List<NativeMenuItem> _blockedWhileInstalling = [];

    // Windows draws the tray menu with Avalonia controls, which are blank without a theme.
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var http = PhotoSources.CreateHttpClient();
            _service = new WallpaperService(
                http,
                WallpaperSetters.ForCurrentPlatform(),
                PhotoSources.All(http, Path.Combine(pictures, "Wallpaper.Switcher Photos")),
                Program.DataFolder,
                Path.Combine(pictures, "Wallpaper.Switcher Favorites"));

            SetUpUpdates(http, desktop);
            desktop.Exit += (_, _) => ConfirmThisVersion();
            DispatcherTimer.RunOnce(ConfirmThisVersion, TimeSpan.FromMinutes(5));
            TrayIcon.SetIcons(this, new TrayIcons { CreateTrayIcon(desktop) });
            WatchScreens();

            // Checking often, not once a day, also covers waking from sleep and being offline.
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            _timer.Tick += async (_, _) =>
            {
                await RunAsync(s => s.RefreshAsync());
                await CheckForUpdateDailyAsync();
                await RestartIfUpdatedAsync(desktop);
            };
            _timer.Start();
            Dispatcher.UIThread.Post(async () =>
            {
                await RunAsync(s => s.RefreshAsync());
                await CheckForUpdateDailyAsync();
                await RestartIfUpdatedAsync(desktop);
            });
        }

        base.OnFrameworkInitializationCompleted();
    }

    private TrayIcon CreateTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var next = new NativeMenuItem { Header = "Next wallpaper" };
        next.Click += async (_, _) =>
        {
            if (!AskForMissingKey())
            {
                await ChangeAsync("Next wallpaper", s => s.NextAsync());
            }
        };

        // At most a display or two needs fetching for, so no "Getting a new wallpaper..." meanwhile.
        _previous.Click += async (_, _) =>
        {
            Trace.TraceInformation("Previous wallpaper");
            await RunAsync(s => s.PreviousAsync());
        };
        MarkPrevious();

        _keep.Click += async (_, _) => await ToggleKeepPictureAsync();
        MarkKeepPicture();

        _favorite.Click += (_, _) => SaveFavorite();
        _hide.Click += async (_, _) => await HideAsync();
        _info.Click += (_, _) => OpenInfo(_service?.State.InfoUrl);

        var settings = new NativeMenuItem { Header = "Settings..." };
        settings.Click += (_, _) => OpenSettings();

        _startAtLogin.Click += (_, _) => ToggleStartAtLogin();
        MarkStartAtLogin();

        var version = new NativeMenuItem { Header = "Version " + AppVersion.Of(typeof(App).Assembly), IsEnabled = false };

        var quit = new NativeMenuItem { Header = "Quit" };
        quit.Click += (_, _) => desktop.Shutdown();

        var pictures = CreatePictureItems();
        _blockedWhileInstalling.AddRange([next, _keep, _hide, settings, _startAtLogin, _autoUpdate]);

        var menu = new NativeMenu();
        foreach (var item in (NativeMenuItemBase[])[ _status, _credit, .. _description, .. pictures, new NativeMenuItemSeparator(), next, _previous, _keep, _hide, _favorite, _info, new NativeMenuItemSeparator(), settings, _startAtLogin, new NativeMenuItemSeparator(), version, _update, _autoUpdate, quit ])
        {
            menu.Items.Add(item);
        }

        using var icon = AssetLoader.Open(new Uri("avares://WallpaperSwitcher/Assets/tray.png"));
        return new TrayIcon { Icon = new WindowIcon(icon), ToolTipText = "Wallpaper Switcher", Menu = menu };
    }

    // The Park Service needs a key. Failing in a line of a closed menu looks like nothing happened, so ask for it.
    private bool AskForMissingKey()
    {
        try
        {
            var settings = Settings.Load(_service!.SettingsPath);
            // Ask only when it is all there is; among others it is simply skipped.
            var concerns = settings.SourceIds is [var only] && only.Equals("nps", StringComparison.OrdinalIgnoreCase);
            if (!concerns || !string.IsNullOrWhiteSpace(settings.NpsApiKey))
            {
                return false;
            }
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            return false;
        }

        Trace.TraceInformation("The National Park Service has no key; opening Settings");
        OpenSettings("Enter a National Park Service key, or choose another source.");
        return true;
    }

    // A change the user asked for can take a while, so say that it has been heard.
    private Task ChangeAsync(string what, Func<WallpaperService, Task> action)
    {
        Trace.TraceInformation(what);
        Say("Getting a new wallpaper...");
        return RunAsync(action);
    }

    private async Task RunAsync(Func<WallpaperService, Task> action)
    {
        if (_installing)
        {
            return;
        }

        _changes++;
        try
        {
            await action(_service!);
            var state = _service!.State;
            if (state.PhotoId is not null)
            {
                Trace.TraceInformation($"Showing {state.SourceId} {state.PhotoId}");
                ShowPictures(clearMessage: true);
            }
        }
        catch (SourceException e)
        {
            Trace.TraceError(e.Message);
            Say(e.Message);
            ShowAfterFailure();
        }
        catch (Exception e)
        {
            // A tray app has nowhere else to report this, and the next tick tries again.
            Trace.TraceError(e.ToString());
            Say(SettingsReadable() ? "Couldn't update the wallpaper" : "The settings file can't be read");
            ShowAfterFailure();
        }
        finally
        {
            // The settings file may have been edited by hand.
            MarkKeepPicture();
            _changes--;
            MarkPrevious();
        }
    }

    // A change can fail after it has already altered what is on screen. The error message stays.
    private void ShowAfterFailure()
    {
        try
        {
            ShowPictures();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
        }
    }

    // Off when there is nothing to go back to, and while an update is installed.
    private void MarkPrevious()
    {
        try
        {
            _previous.IsEnabled = !_installing && _service!.CanGoBack;
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            _previous.IsEnabled = false;
        }
    }

    // Named apart from other failures, since Settings can repair it.
    private bool SettingsReadable()
    {
        try
        {
            Settings.Load(_service!.SettingsPath);
            return true;
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            return false;
        }
    }

    // The tick appears once the choice is saved, after any change under way.
    private async Task ToggleKeepPictureAsync()
    {
        try
        {
            // Throws on a file that can't be read, which a menu click shouldn't replace.
            var keep = !Settings.Load(_service!.SettingsPath).KeepPicture;
            await _service.SetKeepPictureAsync(keep);
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            Say("Couldn't change keeping the picture");
        }

        MarkKeepPicture();
    }

    private void MarkKeepPicture()
    {
        try
        {
            _keep.Header = (Settings.Load(_service!.SettingsPath).KeepPicture ? "\u2713 " : "") + KeepPictureText;
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
        }
    }

    private void ToggleStartAtLogin()
    {
        try
        {
            if (_startup.IsEnabled)
            {
                _startup.Disable();
            }
            else
            {
                _startup.Enable(StartupRegistrations.CurrentCommand());
            }
        }
        catch (SourceException e)
        {
            Say(e.Message);
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            Say("Couldn't change start at login");
        }

        MarkStartAtLogin();
    }

    private void MarkStartAtLogin()
    {
        try
        {
            _startAtLogin.Header = (_startup.IsEnabled ? "\u2713 " : "") + StartAtLoginText;
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            Say("Couldn't read the start at login setting");
        }
    }

    private async Task HideAsync(ShownPhoto? picture = null)
    {
        if (!AskForMissingKey())
        {
            await ChangeAsync("Don't show this again", s => s.HideAsync(picture));
        }
    }

    private void SaveFavorite(ShownPhoto? picture = null)
    {
        try
        {
            Say(_service!.SaveFavorite(picture) is null ? "Nothing to save yet" : "Saved to favorites");
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            Say("Couldn't save the favorite");
        }
    }

    private void OpenInfo(Uri? url)
    {
        if (url is null || url.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }

        Open(url);
    }

    private void Open(Uri url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            Say("Couldn't open the browser");
        }
    }
}
