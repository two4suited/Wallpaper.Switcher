using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Wallpaper.Core;
using Wallpaper.Core.Updates;

namespace Wallpaper.App.Platform;

/// <summary>Updating this particular installed copy.</summary>
internal sealed class Updates
{
    private const string Bundle = "Wallpaper Switcher.app";

    private readonly string? _target;
    private readonly Installer? _installer;

    public Updates(HttpClient http)
    {
        var mac = OperatingSystem.IsMacOS();
        var runtime = (mac ? "osx-" : "win-") + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        Updater = new Updater(http, PublicKey(), runtime, AppVersion.Of(typeof(Updates).Assembly),
            Path.Combine(Program.DataFolder, "updates"));

        _target = Environment.ProcessPath is { } executable ? Installer.Target(executable, mac) : null;
        if (_target is not null)
        {
            _installer = mac
                ? new Installer(_target, Bundle, Path.Combine(Bundle, "Contents", "MacOS", "WallpaperSwitcher"), ExtractWithDitto, ReadVersion)
                : new Installer(_target, "WallpaperSwitcher.exe", "WallpaperSwitcher.exe", ZipFile.ExtractToDirectory, ReadVersion);
        }
    }

    public Updater Updater { get; }

    /// <summary>True when this copy can download, verify and replace itself.</summary>
    public bool CanInstall => Updater.IsRelease && Updater.CanVerify && _installer?.CanWrite() == true;

    /// <summary>Installs a downloaded update if there is one. The caller then restarts.</summary>
    public bool InstallStaged()
    {
        _installer?.CleanUp();
        if (Updater.Staged() is not { } staged || !CanInstall)
        {
            return false;
        }

        try
        {
            _installer!.Install(staged.Archive, staged.Version);
            Updater.Discard();
            return true;
        }
        catch (Exception e)
        {
            // The installed copy is still in place. Drop the download so it isn't retried on every start.
            Trace.TraceError(e.ToString());
            Updater.Discard();
            return false;
        }
    }

    /// <summary>Starts the installed copy. Release the single-instance lock first.</summary>
    public void Start()
    {
        var start = OperatingSystem.IsMacOS()
            ? new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-n", _target! } }
            : new ProcessStartInfo(_target!);
        Process.Start(start)?.Dispose();
    }

    private static string? PublicKey()
    {
        using var stream = typeof(Updates).Assembly.GetManifestResourceStream("update-key.pem");
        return stream is null ? null : new StreamReader(stream).ReadToEnd();
    }

    // ditto keeps the permissions and signature that a macOS bundle needs.
    private static void ExtractWithDitto(string archive, string folder)
    {
        using var process = Process.Start(new ProcessStartInfo("/usr/bin/ditto") { ArgumentList = { "-x", "-k", archive, folder } })!;
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new IOException("The update couldn't be unpacked.");
        }
    }

    private static string ReadVersion(string executable)
    {
        using var process = Process.Start(new ProcessStartInfo(executable) { ArgumentList = { "--version" }, RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill();
            return "";
        }

        return process.ExitCode == 0 ? output.GetAwaiter().GetResult().Trim() : "";
    }
}
