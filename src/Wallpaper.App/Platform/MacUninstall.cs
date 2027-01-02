using System.Diagnostics;
using System.Globalization;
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
            var error = $();
            var url = $.NSURL.fileURLWithPath(argv[0]);
            if (!$.NSFileManager.defaultManager.trashItemAtURLResultingItemURLError(url, null, error)) {
                throw new Error(ObjC.unwrap(error.localizedDescription));
            }
        }
        """;

    // Waits for the app to exit, given its process id, then runs the script on the bundle. Nothing is left to
    // report a failure to, so the app is then shown in the Finder to be dragged to the Trash.
    private const string AfterExit =
        "while kill -0 \"$1\" 2>/dev/null; do sleep 0.2; done; /usr/bin/osascript -l JavaScript -e \"$2\" \"$3\" || /usr/bin/open -R \"$3\"";

    /// <summary>The app bundle that is running, or null where there is nothing to uninstall.</summary>
    public static string? Bundle =>
        OperatingSystem.IsMacOS() && Environment.ProcessPath is { } executable ? Installer.Target(executable, mac: true) : null;

    /// <summary>
    /// Turns off starting at login and leaves a helper that moves the app to the Trash. The caller must then exit:
    /// a single-file app reads its assemblies from its own path, so it can't be moved while it runs.
    /// </summary>
    public static void Run(IStartupRegistration startup)
    {
        var bundle = Bundle ?? throw new SourceException(OperatingSystem.IsWindows()
            ? "Uninstall it in Windows under Settings > Apps."
            : "This copy isn't an installed app.");

        // Found out now, while there is still someone to tell: a disk image, say.
        if (!Installer.CanReplace(bundle))
        {
            throw new SourceException("The app can't be removed from where it is.");
        }

        var startedAtLogin = startup.IsEnabled;
        startup.Disable();
        try
        {
            var start = new ProcessStartInfo("/bin/sh");
            var id = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            foreach (var argument in new[] { "-c", AfterExit, "sh", id, TrashScript, bundle })
            {
                start.ArgumentList.Add(argument);
            }

            using var helper = Process.Start(start) ?? throw new InvalidOperationException("The helper did not start.");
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
