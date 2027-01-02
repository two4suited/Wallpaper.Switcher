using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Wallpaper.App.Platform;
using Wallpaper.Core;

namespace Wallpaper.App;

internal static class Program
{
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wallpaper.Switcher");

    private static IDisposable? _instance;

    public static void ReleaseInstanceLock() => _instance?.Dispose();

    [STAThread]
    public static void Main(string[] args)
    {
        // Exits before touching anything, so a build can be checked for being able to start.
        if (args is ["--version"])
        {
            Console.WriteLine(AppVersion.Of(typeof(Program).Assembly));
            return;
        }

        using var instance = _instance = SingleInstance.TryAcquire(DataFolder);
        if (instance is null)
        {
            Console.Error.WriteLine("Wallpaper Switcher is already running, or its lock file can't be opened.");
            Environment.ExitCode = args is ["--uninstall"] ? 1 : 0;
            return;
        }

        StartLog();

        // The same as Uninstall in Settings, for a terminal and for checking a build.
        if (args is ["--uninstall"])
        {
            try
            {
                MacUninstall.Run(StartupRegistrations.ForCurrentPlatform());
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                Environment.ExitCode = 1;
            }

            return;
        }

        // A downloaded update is put in place before anything else starts.
        if (UpdateAtStartup())
        {
            return;
        }

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    // A menu bar app has no console, so problems are written to a small file beside the settings.
    private static void StartLog()
    {
        try
        {
            var path = Path.Combine(DataFolder, "log.txt");
            if (new FileInfo(path) is { Exists: true, Length: > 1024 * 1024 })
            {
                File.Move(path, path + ".old", overwrite: true);
            }

            var file = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
            Trace.Listeners.Add(new QuietTraceListener(file) { TraceOutputOptions = TraceOptions.DateTime });
            Trace.AutoFlush = true;
            Trace.TraceInformation("Started version " + AppVersion.Of(typeof(Program).Assembly));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // True when this copy was replaced and should exit.
    private static bool UpdateAtStartup()
    {
        var replaced = false;
        try
        {
            using var http = PhotoSources.CreateHttpClient();
            var updates = new Updates(http);
            replaced = updates.RollBackIfFailing() || updates.InstallStaged();
            if (replaced)
            {
                ReleaseInstanceLock();
                updates.Start();
            }
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
        }

        return replaced;
    }
}
