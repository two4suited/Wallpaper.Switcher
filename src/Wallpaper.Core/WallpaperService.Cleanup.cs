using System.Text.RegularExpressions;

namespace Wallpaper.Core;

public sealed partial class WallpaperService
{
    // A backstop for when pictures are never cleared by age.
    private const int CacheLength = 200;

    public string FavoritesFolder => _favoritesFolder;

    /// <summary>
    /// What cleaning up would delete: downloads not shown for <paramref name="olderThanDays"/> days, or all of them
    /// when null. Favorites are included only when asked. The picture on screen is never listed.
    /// </summary>
    public async Task<Cleanup> FindCleanupAsync(int? olderThanDays, bool favorites = false, CancellationToken cancellationToken = default)
    {
        var found = Cleanup.None;
        await Locked(() =>
        {
            found = Find(olderThanDays, favorites);
            return Task.CompletedTask;
        }, cancellationToken);
        return found;
    }

    /// <summary>Deletes what was listed, and returns how many went.</summary>
    public async Task<int> DeleteAsync(Cleanup cleanup, CancellationToken cancellationToken = default)
    {
        var deleted = 0;
        await Locked(() =>
        {
            // Listed a while ago, so check again that none has become the wallpaper.
            var current = State.FileName;
            deleted = cleanup.Files.Count(f => !(Path.GetDirectoryName(f) == _cacheFolder && Path.GetFileName(f) == current) && TryDelete(f));
            return Task.CompletedTask;
        }, cancellationToken);
        return deleted;
    }

    private Cleanup Find(int? olderThanDays, bool favorites)
    {
        var current = State.FileName;
        // A huge number typed into the file means "never", not an impossible date.
        var limit = olderThanDays is { } days ? _time.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(days, 0, 36_500)) : DateTime.MaxValue;
        var photoFolder = PhotoFolder();
        var files = new List<FileInfo>();
        // With the state unreadable there is no telling which download is on screen, so none of them go.
        if (current is not null && Directory.Exists(_cacheFolder) && !Same(_cacheFolder, photoFolder))
        {
            files.AddRange(new DirectoryInfo(_cacheFolder).GetFiles().Where(f => f.Name != current && f.LastWriteTimeUtc < limit));
        }

        // Only files this app saved: the folder is in the user's Pictures and may hold their own.
        if (favorites && Directory.Exists(_favoritesFolder) && !Same(_favoritesFolder, photoFolder))
        {
            files.AddRange(new DirectoryInfo(_favoritesFolder).GetFiles().Where(f => SavedName().IsMatch(f.Name) && f.LastWriteTimeUtc < limit));
        }

        return new Cleanup([.. files.Select(f => f.FullName)], files.Sum(f => f.Length));
    }

    // Keeps the download folder to the age the user chose.
    private void Prune()
    {
        try
        {
            if (!Directory.Exists(_cacheFolder))
            {
                return;
            }

            var days = Settings.Load(SettingsPath).CleanupDays;
            if (days > 0)
            {
                foreach (var file in Find(days, favorites: false).Files)
                {
                    TryDelete(file);
                }
            }

            var current = State.FileName;
            if (current is null || Same(_cacheFolder, PhotoFolder()))
            {
                return;
            }

            foreach (var file in new DirectoryInfo(_cacheFolder).GetFiles().Where(f => f.Name != current)
                .OrderByDescending(f => f.LastWriteTimeUtc).Skip(CacheLength - 1))
            {
                TryDelete(file.FullName);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Tidying can wait; a broken settings file is reported elsewhere.
        }
    }

    // The folder the user takes photos from is theirs, even if it is one of the app's own.
    private string PhotoFolder()
    {
        try
        {
            return Wallpaper.Core.Sources.FolderSource.FullPath(Settings.Load(SettingsPath).PhotoFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return "";
        }
    }

    private static bool Same(string folder, string other) =>
        other.Length > 0 && Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
            .Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(other)), StringComparison.OrdinalIgnoreCase);

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [GeneratedRegex("^[a-z-]+-[0-9A-F]{16}\\.(jpg|png)$")]
    private static partial Regex SavedName();
}
