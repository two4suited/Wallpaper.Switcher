using System.Diagnostics;
using Avalonia.Threading;
using Wallpaper.App.Platform;

namespace Wallpaper.App;

public sealed partial class App
{
    // One change raises several events, and a new screen takes a moment to be ready, so wait for things to settle.
    private readonly DispatcherTimer _reapply = new() { Interval = TimeSpan.FromSeconds(1) };

    private void WatchScreens()
    {
        _reapply.Tick += async (_, _) =>
        {
            _reapply.Stop();
            await ReapplyAsync();
        };

        try
        {
            ScreenEvents.Watch(() => Dispatcher.UIThread.Post(() =>
            {
                _reapply.Stop();
                _reapply.Start();
            }));
        }
        catch (Exception e)
        {
            // The app works without it; a new screen then waits for the next change.
            Trace.TraceError(e.ToString());
        }
    }

    // Nobody asked for this, so the menu is left as it is, and only a failure is logged.
    private async Task ReapplyAsync()
    {
        if (_installing)
        {
            return;
        }

        // Counted as a change, so an update doesn't restart the app in the middle of it.
        _changes++;
        try
        {
            await _service!.ReapplyAsync();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
        }
        finally
        {
            _changes--;
        }
    }
}
