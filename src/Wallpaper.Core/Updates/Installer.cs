namespace Wallpaper.Core.Updates;

/// <summary>
/// Replaces the installed app (a Windows executable or a macOS app bundle) with a downloaded one.
/// The installed copy is only moved aside once the new one is in place beside it and has started.
/// </summary>
public sealed class Installer(string target, string payloadName, string executableInPayload,
    Action<string, string> extract, Func<string, string> readVersion)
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
    public bool CanWrite()
    {
        try
        {
            // A name of its own, so asking never disturbs an install in progress.
            var probe = $"{target}.{Guid.NewGuid():N}";
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Install(string archive, string version)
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

            Delete(Previous);
            Move(target, Previous);
            try
            {
                Move(payload, target);
            }
            catch
            {
                Move(Previous, target);
                throw;
            }
        }
        finally
        {
            TryDelete(Staging);
        }
    }

    /// <summary>Removes what an earlier update left behind.</summary>
    public void CleanUp()
    {
        TryDelete(Staging);

        // With nothing installed, the old copy is the only one left.
        if (File.Exists(target) || Directory.Exists(target))
        {
            TryDelete(Previous);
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
