using System.Security.Cryptography;
using System.Text;

namespace Wallpaper.Core;

public sealed class WallpaperService
{
    private const int HistoryLength = 200;
    private const int CacheLength = 14;

    private readonly HttpClient _http;
    private readonly IWallpaperSetter _setter;
    private readonly string _cacheFolder;
    private readonly string _favoritesFolder;
    private readonly string _statePath;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WallpaperService(HttpClient http, IWallpaperSetter setter, IReadOnlyList<IPhotoSource> sources,
        string dataFolder, string favoritesFolder, TimeProvider? time = null)
    {
        _http = http;
        _setter = setter;
        Sources = sources;
        _cacheFolder = Path.Combine(dataFolder, "images");
        _favoritesFolder = favoritesFolder;
        _statePath = Path.Combine(dataFolder, "state.json");
        SettingsPath = Path.Combine(dataFolder, "settings.json");
        _time = time ?? TimeProvider.System;
    }

    public IReadOnlyList<IPhotoSource> Sources { get; }

    public string SettingsPath { get; }

    public AppState State => AppState.Load(_statePath);

    private DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    /// <summary>Changes the wallpaper if a new one is due; otherwise leaves it alone.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var settings = Settings.Load(SettingsPath);
        var source = Find(settings.Source);
        var state = State;
        var sameSource = state.SourceId == source.Id;

        // Only a daily publisher needs asking more than once a day.
        if (sameSource && state.ChangedOn == Today && !source.PublishesDaily)
        {
            return;
        }

        var photos = await FetchAsync(source, settings, cancellationToken);
        if (source.PublishesDaily)
        {
            // Ids of a daily publisher are dates, so a stale copy of its list changes nothing.
            if (!sameSource || string.CompareOrdinal(photos[0].Id, state.NewestSeenId) > 0)
            {
                await ApplyAsync(source, photos[0], photos[0].Id, cancellationToken);
            }
        }
        else
        {
            await ApplyAsync(source, Pick(source, photos, state), null, cancellationToken);
        }
    }, cancellationToken);

    /// <summary>Shows a different photo from the current source now.</summary>
    public Task NextAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var settings = Settings.Load(SettingsPath);
        var source = Find(settings.Source);
        var state = State;
        var photos = await FetchAsync(source, settings, cancellationToken);

        if (!source.PublishesDaily)
        {
            await ApplyAsync(source, Pick(source, photos, state), null, cancellationToken);
            return;
        }

        // Step back through the days, wrapping to the newest.
        var index = state.SourceId == source.Id ? photos.ToList().FindIndex(p => p.Id == state.PhotoId) : -1;
        var newest = photos[0].Id;
        if (state.SourceId == source.Id && string.CompareOrdinal(state.NewestSeenId, newest) > 0)
        {
            newest = state.NewestSeenId!;
        }

        await ApplyAsync(source, photos[(index + 1) % photos.Count], newest, cancellationToken);
    }, cancellationToken);

    /// <summary>Remembers the source and shows one of its photos.</summary>
    public async Task SelectSourceAsync(string id, CancellationToken cancellationToken = default)
    {
        await Locked(() =>
        {
            (Settings.Load(SettingsPath) with { Source = Find(id).Id }).Save(SettingsPath);
            return Task.CompletedTask;
        }, cancellationToken);
        await RefreshAsync(cancellationToken);
    }

    /// <summary>
    /// Changes the saved settings without overlapping a wallpaper change. A file that can't be read is kept as a
    /// .bak copy and replaced.
    /// </summary>
    public async Task<(Settings Before, Settings After)> UpdateSettingsAsync(Func<Settings, Settings> change,
        CancellationToken cancellationToken = default)
    {
        (Settings, Settings) result = default;
        await Locked(() =>
        {
            Settings before;
            try
            {
                before = Settings.Load(SettingsPath);
            }
            catch (System.Text.Json.JsonException)
            {
                File.Copy(SettingsPath, SettingsPath + ".bak", overwrite: true);
                before = new Settings();
            }

            var after = change(before);
            after.Save(SettingsPath);
            result = (before, after);
            return Task.CompletedTask;
        }, cancellationToken);
        return result;
    }

    /// <summary>Copies the current image to the favorites folder and returns the new path, or null if there is none.</summary>
    public string? SaveFavorite()
    {
        var name = State.FileName;
        if (name is null || !File.Exists(Path.Combine(_cacheFolder, name)))
        {
            return null;
        }

        Directory.CreateDirectory(_favoritesFolder);
        var target = Path.Combine(_favoritesFolder, name);
        File.Copy(Path.Combine(_cacheFolder, name), target, overwrite: true);
        return target;
    }

    private IPhotoSource Find(string id) =>
        Sources.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Sources[0];

    private static async Task<IReadOnlyList<Photo>> FetchAsync(IPhotoSource source, Settings settings, CancellationToken cancellationToken)
    {
        var photos = await source.GetPhotosAsync(settings, cancellationToken);
        return photos.Count > 0 ? photos : throw new SourceException($"{source.Name} has no usable photos.");
    }

    // A random photo not shown recently, or the one shown longest ago once all have been.
    private static Photo Pick(IPhotoSource source, IReadOnlyList<Photo> photos, AppState state)
    {
        var history = state.History.ToList();
        var unseen = photos.Where(p => !history.Contains(Key(source, p))).ToList();
        return unseen.Count > 0
            ? unseen[Random.Shared.Next(unseen.Count)]
            : photos.MinBy(p => history.LastIndexOf(Key(source, p)))!;
    }

    private static string Key(IPhotoSource source, Photo photo) => $"{source.Id}:{photo.Id}";

    // A local file replaced under the same name needs a new copy, and a new path for the OS to notice.
    private static string Version(Photo photo)
    {
        if (!photo.ImageUrl.IsFile)
        {
            return "";
        }

        var file = new FileInfo(photo.ImageUrl.LocalPath);
        return file.Exists ? $"|{file.LastWriteTimeUtc.Ticks}|{file.Length}" : "";
    }

    private async Task ApplyAsync(IPhotoSource source, Photo photo, string? newestSeen, CancellationToken cancellationToken)
    {
        var key = Key(source, photo);
        var stem = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key + Version(photo))))[..16];
        var extension = photo.ImageUrl.AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
        var name = $"{source.Id}-{stem}{extension}";
        var path = Path.Combine(_cacheFolder, name);

        if (!File.Exists(path))
        {
            Directory.CreateDirectory(_cacheFolder);
            await DownloadAsync(photo, path, cancellationToken);
        }

        await _setter.SetAsync(path, cancellationToken);

        var history = State.History.Where(h => h != key).Append(key).TakeLast(HistoryLength).ToList();
        new AppState
        {
            SourceId = source.Id,
            PhotoId = photo.Id,
            FileName = name,
            Title = photo.Title,
            Credit = photo.Credit,
            InfoUrl = photo.InfoUrl,
            ChangedOn = Today,
            NewestSeenId = newestSeen,
            History = history,
        }.Save(_statePath);
        Prune(path);
    }

    private async Task DownloadAsync(Photo photo, string path, CancellationToken cancellationToken)
    {
        var temporary = path + ".tmp";
        if (photo.ImageUrl.IsFile)
        {
            File.Copy(photo.ImageUrl.LocalPath, temporary, overwrite: true);
        }
        else
        {
            var response = await _http.GetAsync(photo.ImageUrl, cancellationToken);
            if (!IsImage(response) && photo.FallbackUrl is not null)
            {
                response.Dispose();
                response = await _http.GetAsync(photo.FallbackUrl, cancellationToken);
            }

            using (response)
            {
                response.EnsureSuccessStatusCode();
                if (!IsImage(response))
                {
                    throw new SourceException("The download is not an image.");
                }

                await File.WriteAllBytesAsync(temporary, await response.Content.ReadAsByteArrayAsync(cancellationToken), cancellationToken);
            }
        }

        File.Move(temporary, path, overwrite: true);
    }

    private static bool IsImage(HttpResponseMessage response) =>
        response.IsSuccessStatusCode &&
        response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

    private void Prune(string current)
    {
        var old = new DirectoryInfo(_cacheFolder).GetFiles()
            .Where(f => f.FullName != Path.GetFullPath(current))
            .OrderByDescending(f => f.CreationTimeUtc)
            .Skip(CacheLength - 1);
        foreach (var file in old)
        {
            file.Delete();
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
