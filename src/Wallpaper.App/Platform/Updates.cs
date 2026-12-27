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
    private readonly Probation _probation = new(Path.Combine(Program.DataFolder, "new-version.txt"));
    private readonly string _version = AppVersion.Of(typeof(Updates).Assembly);

    public Updates(HttpClient http)
    {
        var mac = OperatingSystem.IsMacOS();
        var runtime = (mac ? "osx-" : "win-") + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        Updater = new Updater(http, PublicKey(), runtime, _version,
            Path.Combine(Program.DataFolder, "updates"));

        _target = Environment.ProcessPath is { } executable ? Installer.Target(executable, mac) : null;
        if (_target is not null)
        {
            _installer = mac
                ? new Installer(_target, Bundle, Path.Combine(Bundle, "Contents", "MacOS", "WallpaperSwitcher"), ExtractWithDitto, ReadVersion,
                    OperatingSystem.IsMacOS() ? AtomicSwap.Exchange : null)
                : new Installer(_target, "WallpaperSwitcher.exe", "WallpaperSwitcher.exe", ZipFile.ExtractToDirectory, ReadVersion);
        }
    }

    public Updater Updater { get; }

    /// <summary>True when this copy can download, verify and replace itself.</summary>
    public bool CanInstall => Updater.IsRelease && Updater.CanVerify && _installer?.CanWrite() == true;

    /// <summary>
    /// Installs a downloaded update if there is one. True means this copy's files were replaced,
    /// so the caller must restart or exit. Never throws: an update problem must not stop the app.
    /// </summary>
    public bool InstallStaged()
    {
        string? version = null;
        try
        {
            _installer?.CleanUp();
            if (Updater.Staged() is not { } staged || Updater.HasFailed(staged.Version) || !CanInstall)
            {
                return false;
            }

            version = staged.Version;
            _installer!.Install(staged.Archive, version, keepPrevious: _probation.Pending);
        }
        catch (Exception e)
        {
            // The installed copy is still in place. Drop the download so it isn't retried on every start.
            Trace.TraceError(e.ToString());
            if (version is not null)
            {
                Updater.MarkFailed(version);
                Updater.Discard();
            }

            return false;
        }

        _probation.Begin(version);
        Updater.Discard();
        return true;
    }

    /// <summary>
    /// Puts the previous version back if this one has repeatedly started without ever staying up. True means the
    /// files were replaced, so the caller must restart or exit.
    /// </summary>
    public bool RollBackIfFailing()
    {
        try
        {
            if (!_probation.StartFailsTooOften(_version) || _installer?.RollBack() != true)
            {
                return false;
            }

            Trace.TraceError($"Version {_version} didn't stay running; put the previous one back.");
            Updater.MarkFailed(_version);
            _probation.End();
            return true;
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
            return false;
        }
    }

    /// <summary>This version has stayed up or been quit normally, so the previous one can go.</summary>
    public void Confirm()
    {
        _probation.End();
        _installer?.Confirm();
    }

    /// <summary>Starts the installed copy. Release the single-instance lock first.</summary>
    public void Start()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Process.Start(new ProcessStartInfo(_target!))?.Dispose();
            return;
        }

        // Wait for open to hand over: exiting first can take it down with us under launchd.
        using var open = Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-n", _target! } })!;
        if (!open.WaitForExit(TimeSpan.FromSeconds(30)) || open.ExitCode != 0)
        {
            throw new InvalidOperationException("The updated app didn't start.");
        }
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
