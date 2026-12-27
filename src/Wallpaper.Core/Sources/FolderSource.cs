namespace Wallpaper.Core.Sources;

/// <summary>The user's own photos.</summary>
public sealed class FolderSource(string defaultFolder) : IPhotoSource
{
    public string Id => "folder";

    public string Name => "My photo folder";

    public Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        var folder = string.IsNullOrWhiteSpace(settings.PhotoFolder) ? defaultFolder : settings.PhotoFolder;
        Directory.CreateDirectory(folder);
        IReadOnlyList<Photo> photos = Directory.EnumerateFiles(folder)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png")
            .Select(f => new Photo(Path.GetFileName(f), Path.GetFileNameWithoutExtension(f), "", new Uri(Path.GetFullPath(f))))
            .ToList();

        return photos.Count > 0 ? Task.FromResult(photos) : throw new SourceException("Your photo folder has no JPG or PNG files.");
    }
}
