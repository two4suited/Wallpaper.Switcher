using System.Diagnostics;
using Wallpaper.Core;
using Wallpaper.Core.Startup;
using Wallpaper.Core.Updates;

namespace Wallpaper.App.Platform;

/// <summary>
/// Removes an installed macOS app. Dragging it to the Trash runs nothing, which would leave its login entry behind.
/// Windows has its uninstaller for this.
/// </summary>
internal static class MacUninstall
{
    private const string TrashScript = """
        ObjC.import('Foundation');
        function run(argv) {
            var error = Ref();
            var url = $.NSURL.fileURLWithPath(argv[0]);
            if (!$.NSFileManager.defaultManager.trashItemAtURLResultingItemURLError(url, null, error)) {
                throw new Error(ObjC.unwrap(error[0].localizedDescription));
            }
        }
        """;

    /// <summary>The app bundle that is running, or null where there is nothing to uninstall.</summary>
    public static string? Bundle =>
        OperatingSystem.IsMacOS() && Environment.ProcessPath is { } executable ? Installer.Target(executable, mac: true) : null;

    /// <summary>Turns off starting at login and moves the app to the Trash. The caller must then exit.</summary>
    public static void Run(IStartupRegistration startup)
    {
        var bundle = Bundle ?? throw new SourceException("This copy isn't an installed app.");
        var startedAtLogin = startup.IsEnabled;
        startup.Disable();
        try
        {
            var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardError = true };
            foreach (var argument in new[] { "-l", "JavaScript", "-e", TrashScript, bundle })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start) ?? throw new InvalidOperationException("osascript did not start.");
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                Trace.TraceError(error);
                throw new SourceException("Couldn't move the app to the Trash.");
            }
        }
        catch
        {
            // Still installed, so keep starting it.
            if (startedAtLogin)
            {
                startup.Enable(StartupRegistrations.CurrentCommand());
            }

            throw;
        }
    }
}
