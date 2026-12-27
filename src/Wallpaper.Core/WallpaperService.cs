namespace Wallpaper.Core;

public sealed class WallpaperService
{
    private readonly HttpClient _http;
    private readonly IWallpaperSetter _setter;
    private readonly string _cacheFolder;
    private readonly string _favoritesFolder;
    private readonly string _statePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WallpaperService(HttpClient http, IWallpaperSetter setter, string dataFolder, string favoritesFolder)
    {
        _http = http;
        _setter = setter;
        _cacheFolder = Path.Combine(dataFolder, "images");
        _favoritesFolder = favoritesFolder;
        _statePath = Path.Combine(dataFolder, "state.json");
    }

    public BingImage? Current { get; private set; }

    /// <summary>Applies the newest image if it hasn't been seen yet; otherwise leaves the user's choice alone.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var images = await FetchAsync(cancellationToken);
        var state = AppState.Load(_statePath);
        var newest = images[0];

        // Only a later date counts, so a stale copy of the feed changes nothing.
        if (string.CompareOrdinal(newest.Date, state.NewestSeenDate) > 0)
        {
            await ApplyAsync(newest, newest.Date, cancellationToken);
        }
        else
        {
            Current = images.FirstOrDefault(i => i.Date == state.CurrentDate);
        }
    }, cancellationToken);

    /// <summary>Moves to the next older image, wrapping back to the newest.</summary>
    public Task NextAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var images = await FetchAsync(cancellationToken);
        var state = AppState.Load(_statePath);
        var index = images.ToList().FindIndex(i => i.Date == state.CurrentDate);
        var newestSeen = string.CompareOrdinal(images[0].Date, state.NewestSeenDate) > 0 ? images[0].Date : state.NewestSeenDate!;

        await ApplyAsync(images[(index + 1) % images.Count], newestSeen, cancellationToken);
    }, cancellationToken);

    /// <summary>Copies the current image to the favorites folder and returns the new path, or null if there is none.</summary>
    public string? SaveFavorite()
    {
        var date = AppState.Load(_statePath).CurrentDate;
        if (date is null || !File.Exists(CachePath(date)))
        {
            return null;
        }

        Directory.CreateDirectory(_favoritesFolder);
        var target = Path.Combine(_favoritesFolder, Path.GetFileName(CachePath(date)));
        File.Copy(CachePath(date), target, overwrite: true);
        return target;
    }

    private string CachePath(string date) => Path.Combine(_cacheFolder, $"bing-{date}.jpg");

    private async Task<IReadOnlyList<BingImage>> FetchAsync(CancellationToken cancellationToken)
    {
        var images = BingFeed.Parse(await _http.GetStringAsync(BingFeed.FeedUrl, cancellationToken));
        return images.Count > 0 ? images : throw new FormatException("The feed has no usable images.");
    }

    private async Task ApplyAsync(BingImage image, string newestDate, CancellationToken cancellationToken)
    {
        var path = CachePath(image.Date);
        if (!File.Exists(path))
        {
            await DownloadAsync(image, path, cancellationToken);
        }

        await _setter.SetAsync(path, cancellationToken);
        new AppState(image.Date, newestDate).Save(_statePath);
        Current = image;
        Prune();
    }

    private async Task DownloadAsync(BingImage image, string path, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_cacheFolder);

        var response = await _http.GetAsync(image.ImageUrl, cancellationToken);
        if (!IsImage(response))
        {
            response.Dispose();
            response = await _http.GetAsync(image.FallbackUrl, cancellationToken);
        }

        using (response)
        {
            response.EnsureSuccessStatusCode();
            if (!IsImage(response))
            {
                throw new FormatException("The download is not an image.");
            }

            var temporary = path + ".tmp";
            await File.WriteAllBytesAsync(temporary, await response.Content.ReadAsByteArrayAsync(cancellationToken), cancellationToken);
            File.Move(temporary, path, overwrite: true);
        }
    }

    private static bool IsImage(HttpResponseMessage response) =>
        response.IsSuccessStatusCode &&
        response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

    // Keeps the two newest weeks of downloads; file names sort by date.
    private void Prune()
    {
        foreach (var old in Directory.GetFiles(_cacheFolder, "bing-*.jpg").OrderDescending().Skip(14))
        {
            File.Delete(old);
        }
    }

    private async Task Locked(Func<Task> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await action();
        }
        finally
        {
            _gate.Release();
        }
    }
}
