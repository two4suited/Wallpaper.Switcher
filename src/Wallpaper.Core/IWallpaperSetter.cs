namespace Wallpaper.Core;

public interface IWallpaperSetter
{
    Task SetAsync(string imagePath, CancellationToken cancellationToken = default);
}
