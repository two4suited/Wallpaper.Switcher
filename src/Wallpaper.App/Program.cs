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
        using var instance = SingleInstance.TryAcquire(DataFolder);
        if (instance is null)
        {
            Console.Error.WriteLine("Wallpaper Switcher is already running.");
            return;
        }

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}
