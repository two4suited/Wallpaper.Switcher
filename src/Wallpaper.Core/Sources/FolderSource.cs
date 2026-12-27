namespace Wallpaper.Core.Sources;

/// <summary>The user's own photos.</summary>
public sealed class FolderSource(string defaultFolder) : IPhotoSource
{
    public string Id => "folder";

    public string Name => "My photo folder";

    // These are the user's own choice, whatever their size.
    public bool SkipsSmallPictures => false;

    public Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        var folder = Resolve(settings.PhotoFolder);
        IReadOnlyList<Photo> photos = Directory.EnumerateFiles(folder)
            .Where(f => !Path.GetFileName(f).StartsWith('.'))
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png")
            .Select(f => new Photo(Path.GetFileName(f), Path.GetFileNameWithoutExtension(f), "", new Uri(Path.GetFullPath(f))))
            .ToList();

        return photos.Count > 0 ? Task.FromResult(photos) : throw new SourceException("Your photo folder has no JPG or PNG files.");
    }

    /// <summary>The setting with a leading ~ expanded, or "" if it isn't a full path.</summary>
    internal static string FullPath(string setting)
    {
        var folder = (setting ?? "").Trim(); // the file may say null
        if (folder == "~" || folder.StartsWith("~/", StringComparison.Ordinal))
        {
            folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + folder[1..];
        }

        return Path.IsPathFullyQualified(folder) ? folder : "";
    }

    // Only the default folder is created; a mistyped one of the user's own is reported instead.
    private string Resolve(string setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            Directory.CreateDirectory(defaultFolder);
            return defaultFolder;
        }

        var folder = FullPath(setting);
        return Directory.Exists(folder)
            ? folder
            : throw new SourceException("PhotoFolder in settings is not an existing full path.");
    }
}
