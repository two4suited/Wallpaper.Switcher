using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Wallpaper.Core;

namespace Wallpaper.App;

internal static class Program
{
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wallpaper.Switcher");

    [STAThread]
    public static void Main(string[] args)
    {
        // Exits before touching anything, so a build can be checked for being able to start.
        if (args is ["--version"])
        {
            Console.WriteLine(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
            return;
        }

        using var instance = SingleInstance.TryAcquire(DataFolder);
        if (instance is null)
        {
            Console.Error.WriteLine("Wallpaper Switcher is already running, or its lock file can't be opened.");
            return;
        }

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}
