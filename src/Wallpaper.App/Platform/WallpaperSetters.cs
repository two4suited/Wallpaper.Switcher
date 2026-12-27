using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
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
    public Task SetAsync(string imagePath, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        if (!SystemParametersInfo(SetDesktopWallpaper, 0, imagePath, UpdateIniFile | SendChange))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }, cancellationToken);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, string value, uint flags);
}

[SupportedOSPlatform("macos")]
internal sealed class MacWallpaperSetter : IWallpaperSetter
{
    public async Task SetAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        // The path is passed as an argument so it is never read as script text.
        var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardError = true };
        foreach (var argument in new[]
        {
            "-e", "on run argv",
            "-e", "tell application \"System Events\" to tell every desktop to set picture to (item 1 of argv)",
            "-e", "end run",
            imagePath,
        })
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
