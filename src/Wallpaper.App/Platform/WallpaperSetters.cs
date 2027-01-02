using System.ComponentModel;
using System.Diagnostics;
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
}

[SupportedOSPlatform("macos")]
internal sealed class MacWallpaperSetter : IWallpaperSetter
{
    // Scales the picture up or down on every screen. Where the shapes differ, it is either cropped to cover
    // the screen or shown whole on black.
    private const string SetScript = """
        ObjC.import('AppKit');
        function run(argv) {
            var url = $.NSURL.fileURLWithPath(argv[0]);
            var options = $.NSMutableDictionary.alloc.init;
            options.setObjectForKey($.NSNumber.numberWithInt($.NSImageScaleProportionallyUpOrDown), $.NSWorkspaceDesktopImageScalingKey);
            options.setObjectForKey($.NSNumber.numberWithBool(argv[1] === 'fill'), $.NSWorkspaceDesktopImageAllowClippingKey);
            options.setObjectForKey($.NSColor.colorWithSRGBRedGreenBlueAlpha(0, 0, 0, 1), $.NSWorkspaceDesktopImageFillColorKey);
            var screens = $.NSScreen.screens;
            for (var i = 0; i < screens.count; i++) {
                // $() is an empty NSError to fill in; reading one received through Ref() crashes osascript.
                var error = $();
                if (!$.NSWorkspace.sharedWorkspace.setDesktopImageURLForScreenOptionsError(url, screens.objectAtIndex(i), options, error)) {
                    throw new Error(ObjC.unwrap(error.localizedDescription));
                }
            }
        }
        """;

    public async Task SetAsync(string imagePath, bool fill, CancellationToken cancellationToken = default)
    {
        // Asking AppKit, not System Events, lets the scaling be set too, and needs no permission.
        // The path is passed as an argument so it is never read as script text.
        var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardError = true };
        foreach (var argument in new[] { "-l", "JavaScript", "-e", SetScript, imagePath, fill ? "fill" : "fit" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("osascript did not start.");

        // Don't let a hung script (an unanswered permission prompt, say) block later updates.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        string error;
        try
        {
            error = await process.StandardError.ReadToEndAsync(timeout.Token);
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
    }
}
