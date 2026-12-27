namespace Wallpaper.Core;

public interface IPhotoSource
{
    string Id { get; }

    string Name { get; }

    /// <summary>True when the source publishes its own picture of the day, listed first.</summary>
    bool PublishesDaily => false;

    /// <summary>True when pictures too small for a large screen should be passed over.</summary>
    bool SkipsSmallPictures => true;

    Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default);

    /// <summary>Fills in what is only worth looking up for the picture about to be shown.</summary>
    Task<Photo> CompleteAsync(Photo photo, CancellationToken cancellationToken = default) => Task.FromResult(photo);
}
