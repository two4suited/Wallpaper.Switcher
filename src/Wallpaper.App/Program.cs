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
            return;
        }

        // A downloaded update is put in place before anything else starts.
        using (var http = PhotoSources.CreateHttpClient())
        {
            var updates = new Updates(http);
            if (updates.InstallStaged())
            {
                ReleaseInstanceLock();
                updates.Start();
                return;
            }
        }

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}
