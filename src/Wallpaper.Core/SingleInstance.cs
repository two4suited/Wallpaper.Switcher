namespace Wallpaper.Core;

/// <summary>
/// Holds a lock file open so a second copy can tell the app is already running.
/// The system releases it when the process ends, even after a crash.
/// </summary>
public static class SingleInstance
{
    /// <summary>Returns the lock to keep until exit, or null if it can't be taken, usually because another copy holds it.</summary>
    public static IDisposable? TryAcquire(string folder)
    {
        Directory.CreateDirectory(folder);
        try
        {
            return new FileStream(Path.Combine(folder, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
