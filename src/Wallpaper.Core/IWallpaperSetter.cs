namespace Wallpaper.Core;

public interface IWallpaperSetter
{
    /// <param name="fill">Crop the picture to cover the screen, instead of showing all of it.</param>
    Task SetAsync(string imagePath, bool fill, CancellationToken cancellationToken = default);
}
