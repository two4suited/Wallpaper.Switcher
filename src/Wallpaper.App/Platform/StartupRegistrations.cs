using System.Runtime.Versioning;
using Microsoft.Win32;
using Wallpaper.Core;
using Wallpaper.Core.Startup;

namespace Wallpaper.App.Platform;

internal static class StartupRegistrations
{
    public static IStartupRegistration ForCurrentPlatform() =>
        OperatingSystem.IsWindows() ? new WindowsStartup()
        : OperatingSystem.IsMacOS() ? new LaunchAgentStartup(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents"))
        : throw new PlatformNotSupportedException("Only Windows and macOS are supported.");

    public static LaunchCommand CurrentCommand() => LaunchCommand.For(
        Environment.ProcessPath ?? throw new InvalidOperationException("The process path is unknown."),
        AppContext.BaseDirectory,
        typeof(Program).Assembly.GetName().Name!);
}

/// <summary>A value under the current user's Run key.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsStartup : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Wallpaper.Switcher";

    // Windows documents this as the longest command a Run value may hold.
    private const int MaxCommandLength = 260;

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is not null;
        }
    }

    public void Enable(LaunchCommand command)
    {
        var line = command.ToWindowsCommandLine();
        if (line.Length > MaxCommandLength)
        {
            throw new SourceException("Move the app to a shorter path to start it at login.");
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, line, RegistryValueKind.String);
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
