namespace Wallpaper.Core.Updates;

/// <summary>
/// Replaces the installed app (a Windows executable or a macOS app bundle) with a downloaded one.
/// The installed copy is only moved aside once the new one is in place beside it and has started.
/// </summary>
public sealed class Installer(string target, string payloadName, string executableInPayload,
    Action<string, string> extract, Func<string, string> readVersion, Action<string, string>? exchange = null)
{
    private string Staging => target + ".update-new";

    private string Previous => target + ".update-old";

    /// <summary>What to replace for this running executable, or null if it isn't an installed release.</summary>
    public static string? Target(string executable, bool mac)
    {
        if (!mac)
        {
            return Path.GetFileName(executable).Equals("WallpaperSwitcher.exe", StringComparison.OrdinalIgnoreCase) ? executable : null;
        }

        var macOs = Path.GetDirectoryName(executable);
        var contents = Path.GetDirectoryName(macOs);
        var bundle = Path.GetDirectoryName(contents);
        return Path.GetFileName(macOs) == "MacOS" && Path.GetFileName(contents) == "Contents" &&
            bundle?.EndsWith(".app", StringComparison.OrdinalIgnoreCase) == true ? bundle : null;
    }

    /// <summary>False when the app sits somewhere it can't be replaced.</summary>
    public bool CanWrite() => CanReplace(target);

    /// <summary>False when what is at this path can't be moved or replaced.</summary>
    public static bool CanReplace(string path)
    {
        try
        {
            // A name of its own, so asking never disturbs an install in progress.
            var probe = $"{path}.{Guid.NewGuid():N}";
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <param name="keepPrevious">
    /// True when the installed version hasn't proved itself yet: the copy kept from before it is the better one.
    /// </param>
    public void Install(string archive, string version, bool keepPrevious = false)
    {
        try
        {
            Delete(Staging);
            Directory.CreateDirectory(Staging);
            extract(archive, Staging);
            var payload = Path.Combine(Staging, payloadName);
            if (readVersion(Path.Combine(Staging, executableInPayload)) != version)
            {
                throw new SourceException("The downloaded app doesn't start.");
            }

            var keep = Previous;
            if (keepPrevious && (File.Exists(Previous) || Directory.Exists(Previous)))
            {
                keep = Path.Combine(Staging, "replaced");
            }
            else
            {
                Delete(Previous);
            }

            Replace(payload, keep);
        }
        finally
        {
            TryDelete(Staging);
        }
    }

    /// <summary>Removes what an interrupted update left behind.</summary>
    public void CleanUp() => TryDelete(Staging);

    /// <summary>Drops the copy kept from before the last update, once the new one has proved itself.</summary>
    public void Confirm()
    {
        // With nothing installed, the old copy is the only one left.
        if (File.Exists(target) || Directory.Exists(target))
        {
            TryDelete(Previous);
        }
    }

    /// <summary>Puts the previous copy back. False if there is none, or it doesn't start.</summary>
    public bool RollBack()
    {
        if (!File.Exists(Previous) && !Directory.Exists(Previous))
        {
            return false;
        }

        // Start the old copy first: that shows it works, and loads what starting a process needs. A single-file app
        // reads its assemblies from its own path, so nothing new can be loaded once the files have been swapped.
        var executable = Path.GetRelativePath(payloadName, executableInPayload);
        if (readVersion(executable == "." ? Previous : Path.Combine(Previous, executable)).Length == 0)
        {
            return false;
        }

        Delete(Staging);
        Replace(Previous, Staging);
        TryDelete(Staging);
        return true;
    }

    // Puts replacement at the target and leaves what was there at keep.
    private void Replace(string replacement, string keep)
    {
        if (exchange is not null)
        {
            exchange(replacement, target);
            Move(replacement, keep);
            return;
        }

        Move(target, keep);
        try
        {
            Move(replacement, target);
        }
        catch
        {
            Move(keep, target);
            throw;
        }
    }

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from))
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to);
        }
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
        else if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    // A leftover that is still in use is removed the next time.
    private static void TryDelete(string path)
    {
        try
        {
            Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
