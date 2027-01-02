namespace Wallpaper.Core;

public interface IWallpaperSetter
{
    /// <param name="fill">Crop the picture to cover the screen, instead of showing all of it.</param>
    Task SetAsync(string imagePath, bool fill, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives each display its own picture, in the system's order of displays. With more displays than pictures,
    /// they repeat; pictures beyond the last display aren't shown.
    /// </summary>
    Task SetEachAsync(IReadOnlyList<string> imagePaths, bool fill, CancellationToken cancellationToken = default);

    /// <summary>How many displays can show a picture of their own.</summary>
    Task<int> CountDisplaysAsync(CancellationToken cancellationToken = default);
}
