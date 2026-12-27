using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Wallpaper.App.Platform;
using Wallpaper.Core;

namespace Wallpaper.App;

public sealed class App : Application
{
    private readonly NativeMenuItem _status = new() { Header = "Starting...", IsEnabled = false };
    private readonly NativeMenuItem _info = new() { Header = "Photo info", IsEnabled = false };
    private WallpaperService? _service;
    private DispatcherTimer? _timer;

    // Windows draws the tray menu with Avalonia controls, which are blank without a theme.
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _service = new WallpaperService(
                new HttpClient { Timeout = TimeSpan.FromSeconds(60) },
                WallpaperSetters.ForCurrentPlatform(),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wallpaper.Switcher"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Wallpaper.Switcher Favorites"));

            TrayIcon.SetIcons(this, new TrayIcons { CreateTrayIcon(desktop) });

            // Checking often, not once a day, also covers waking from sleep and being offline.
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            _timer.Tick += async (_, _) => await RunAsync(s => s.RefreshAsync());
            _timer.Start();
            Dispatcher.UIThread.Post(async () => await RunAsync(s => s.RefreshAsync()));
        }

        base.OnFrameworkInitializationCompleted();
    }

    private TrayIcon CreateTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var next = new NativeMenuItem { Header = "Next wallpaper" };
        next.Click += async (_, _) => await RunAsync(s => s.NextAsync());

        var favorite = new NativeMenuItem { Header = "Save to favorites" };
        favorite.Click += (_, _) => SaveFavorite();

        _info.Click += (_, _) => OpenInfo();

        var quit = new NativeMenuItem { Header = "Quit" };
        quit.Click += (_, _) => desktop.Shutdown();

        var menu = new NativeMenu();
        foreach (var item in new NativeMenuItemBase[] { _status, new NativeMenuItemSeparator(), next, favorite, _info, new NativeMenuItemSeparator(), quit })
        {
            menu.Items.Add(item);
        }

        using var icon = AssetLoader.Open(new Uri("avares://Wallpaper.App/Assets/tray.png"));
        return new TrayIcon { Icon = new WindowIcon(icon), ToolTipText = "Wallpaper Switcher", Menu = menu };
    }

    private async Task RunAsync(Func<WallpaperService, Task> action)
    {
        try
        {
            await action(_service!);
            if (_service!.Current is { } current)
            {
                _status.Header = current.Title.Length > 0 ? current.Title : current.Copyright;
                _info.IsEnabled = current.InfoUrl is not null;
            }
        }
        catch (Exception e)
        {
            // A tray app has nowhere else to report this, and the next tick tries again.
            Trace.TraceError(e.ToString());
            _status.Header = "Couldn't update the wallpaper";
        }
    }

    private void SaveFavorite()
    {
        try
        {
            _status.Header = _service!.SaveFavorite() is null ? "Nothing to save yet" : "Saved to favorites";
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            _status.Header = "Couldn't save the favorite";
        }
    }

    private void OpenInfo()
    {
        if (_service?.Current?.InfoUrl is not { } url)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            _status.Header = "Couldn't open the browser";
        }
    }
}
