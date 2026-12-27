namespace Wallpaper.Core;

public interface IPhotoSource
{
    string Id { get; }

    string Name { get; }

    /// <summary>True when the source publishes its own picture of the day, listed first.</summary>
    bool PublishesDaily => false;

    Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default);
}
