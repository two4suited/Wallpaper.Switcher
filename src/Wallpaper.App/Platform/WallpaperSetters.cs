using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Wallpaper.Core;

namespace Wallpaper.App.Platform;

internal static class WallpaperSetters
{
    public static IWallpaperSetter ForCurrentPlatform() =>
        OperatingSystem.IsWindows() ? new WindowsWallpaperSetter()
        : OperatingSystem.IsMacOS() ? new MacWallpaperSetter()
        : throw new PlatformNotSupportedException("Only Windows and macOS are supported.");
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsWallpaperSetter : IWallpaperSetter
{
    private const uint SetDesktopWallpaper = 0x0014;
    private const uint UpdateIniFile = 0x01;
    private const uint SendChange = 0x02;

    // Each monitor has its own wallpaper through IDesktopWallpaper (Windows 8 and later).
    public Task SetEachAsync(IReadOnlyList<string> imagePaths, bool fill, CancellationToken cancellationToken = default) => Task.Run(() =>
        WithDesktop(desktop =>
        {
            var monitors = Monitors(desktop);
            desktop.SetPosition(fill ? DesktopWallpaperPosition.Fill : DesktopWallpaperPosition.Fit);
            for (var i = 0; i < monitors.Count; i++)
            {
                desktop.SetWallpaper(monitors[i], imagePaths[i % imagePaths.Count]);
            }

            return 0;
        }), cancellationToken);

    public Task<int> CountDisplaysAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => WithDesktop(desktop => Monitors(desktop).Count), cancellationToken);

    private static T WithDesktop<T>(Func<IDesktopWallpaper, T> action)
    {
        var desktop = (IDesktopWallpaper)new DesktopWallpaper();
        try
        {
            return action(desktop);
        }
        finally
        {
            Marshal.ReleaseComObject(desktop);
        }
    }

    // The attached monitors: the main one first, then from left to right. Windows also lists ones that are gone.
    private static List<string> Monitors(IDesktopWallpaper desktop)
    {
        var attached = new List<(string Id, Rect Area)>();
        var count = desktop.GetMonitorDevicePathCount();
        for (uint i = 0; i < count; i++)
        {
            var id = desktop.GetMonitorDevicePathAt(i);
            // S_OK only for an attached monitor. Duplicated monitors share an area and count once.
            if (desktop.GetMonitorRect(id, out var area) == 0 && !attached.Any(m => m.Area.Equals(area)))
            {
                attached.Add((id, area));
            }
        }

        return [.. attached.OrderBy(m => (m.Area.Left, m.Area.Top) != (0, 0)).ThenBy(m => m.Area.Left).ThenBy(m => m.Area.Top)
            .Select(m => m.Id)];
    }

    // The call notifies other windows and can be slow, so keep it off the UI thread.
    public Task SetAsync(string imagePath, bool fill, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        SetStyle(fill);
        if (!SystemParametersInfo(SetDesktopWallpaper, 0, imagePath, UpdateIniFile | SendChange))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }, cancellationToken);

    // "Fill" (10) crops to cover the screen; "Fit" (6) shows the whole picture.
    private static void SetStyle(bool fill)
    {
        using var desktop = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop");
        desktop.SetValue("WallpaperStyle", fill ? "10" : "6");
        desktop.SetValue("TileWallpaper", "0");
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, string value, uint flags);

#pragma warning disable CS0649 // Filled in by Windows.
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }
#pragma warning restore CS0649

    private enum DesktopWallpaperPosition
    {
        Center,
        Tile,
        Stretch,
        Fit,
        Fill,
        Span,
    }

    // The methods must stay in the order the interface declares them; those after SetPosition aren't needed.
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint index);

        uint GetMonitorDevicePathCount();

        [PreserveSig]
        int GetMonitorRect([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out Rect area);

        void SetBackgroundColor(uint color);

        uint GetBackgroundColor();

        void SetPosition(DesktopWallpaperPosition position);
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaper;
}

[SupportedOSPlatform("macos")]
internal sealed class MacWallpaperSetter : IWallpaperSetter
{
    // Scales each picture up or down to its screen. Where the shapes differ, it is either cropped to cover
    // the screen or shown whole on black. The screens take the pictures in turn, so one picture goes to all.
    private const string SetScript = """
        ObjC.import('AppKit');
        function run(argv) {
            var options = $.NSMutableDictionary.alloc.init;
            options.setObjectForKey($.NSNumber.numberWithInt($.NSImageScaleProportionallyUpOrDown), $.NSWorkspaceDesktopImageScalingKey);
            options.setObjectForKey($.NSNumber.numberWithBool(argv[0] === 'fill'), $.NSWorkspaceDesktopImageAllowClippingKey);
            options.setObjectForKey($.NSColor.colorWithSRGBRedGreenBlueAlpha(0, 0, 0, 1), $.NSWorkspaceDesktopImageFillColorKey);
            var screens = $.NSScreen.screens;
            for (var i = 0; i < screens.count; i++) {
                var url = $.NSURL.fileURLWithPath(argv[1 + i % (argv.length - 1)]);
                // $() is an empty NSError to fill in; reading one received through Ref() crashes osascript.
                var error = $();
                if (!$.NSWorkspace.sharedWorkspace.setDesktopImageURLForScreenOptionsError(url, screens.objectAtIndex(i), options, error)) {
                    throw new Error(ObjC.unwrap(error.localizedDescription));
                }
            }
        }
        """;

    private const string CountScript = """
        ObjC.import('AppKit');
        function run() {
            return String($.NSScreen.screens.count);
        }
        """;

    public Task SetAsync(string imagePath, bool fill, CancellationToken cancellationToken = default) =>
        SetEachAsync([imagePath], fill, cancellationToken);

    public async Task<int> CountDisplaysAsync(CancellationToken cancellationToken = default) =>
        int.Parse(await RunAsync(CountScript, [], cancellationToken), CultureInfo.InvariantCulture);

    public Task SetEachAsync(IReadOnlyList<string> imagePaths, bool fill, CancellationToken cancellationToken = default) =>
        // The paths are passed as arguments so they are never read as script text.
        RunAsync(SetScript, [fill ? "fill" : "fit", .. imagePaths], cancellationToken);

    private static async Task<string> RunAsync(string script, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        // Asking AppKit, not System Events, lets the scaling be set too, and needs no permission.
        var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-l", "JavaScript", "-e", script }.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("osascript did not start.");

        // Don't let a hung script (an unanswered permission prompt, say) block later updates.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        string error, output;
        try
        {
            // Both are read as they come, so neither can fill up and stall the script.
            var reading = process.StandardOutput.ReadToEndAsync(timeout.Token);
            error = await process.StandardError.ReadToEndAsync(timeout.Token);
            output = await reading;
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"osascript failed: {error}");
        }

        return output.Trim();
    }
}
