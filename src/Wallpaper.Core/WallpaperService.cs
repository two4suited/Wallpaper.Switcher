using System.Security.Cryptography;
using System.Text;

namespace Wallpaper.Core;

public sealed partial class WallpaperService
{
    private const int HistoryLength = 200;
    private const int Attempts = 6;
    private const long MaxDownloadBytes = 40_000_000;
    private const long MaxPixels = 100_000_000;

    // Pictures found to be too small, so they aren't downloaded again while the app runs.
    private readonly HashSet<string> _unfit = [];

    // Downloads that failed. They are tried after everything else, not dropped: the cause may pass.
    private readonly HashSet<string> _failed = [];

    // The newest picture each source listed last time, hidden or not.
    private readonly Dictionary<string, string> _feedNewest = [];

    // The keep choice last asked for, while a change holds the gate and it isn't saved yet.
    private readonly Lock _keepLock = new();
    private bool? _keepRequested;
    private int _keepRequests;

    // Whether the change under way is one nobody asked for. Only touched while holding the gate.
    private bool _automatic;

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
        _hiddenPath = Path.Combine(dataFolder, "hidden.json");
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
        _automatic = true;
        try
        {
            await ChangeIfDueAsync(cancellationToken);
        }
        finally
        {
            _automatic = false;
        }
    }, cancellationToken);

    private async Task ChangeIfDueAsync(CancellationToken cancellationToken)
    {
        var settings = Settings.Load(SettingsPath);
        var selected = Selected(settings);
        var state = State;

        // Old pictures go even on a day when the wallpaper stays.
        Prune();

        // Still up only if moving off it failed after it was hidden.
        var hidden = IsHidden(state);

        // A kept picture that has gone missing is replaced by the next change, and the replacement is then kept.
        if (!hidden && settings.KeepPicture && HasPicture(state))
        {
            return;
        }

        var schedule = new ChangeSchedule(settings.ChangeHours);
        var due = schedule.IsDue(state, _time.GetUtcNow(), Today);

        // A picture the user went back to stays until a change is due, unless they have since changed the sources.
        if (!hidden && !due && state.RestoredUnder is { } chosenUnder && chosenUnder == settings.Source)
        {
            return;
        }

        // Several sources take turns, one each time a change is due.
        if (selected.Count > 1)
        {
            var dropped = selected.All(s => s.Id != state.SourceId);
            if (hidden || due || dropped)
            {
                // More often than daily, a daily publisher gets one turn a day, so the others fill the rest.
                var turn = InTurn(selected, state.SourceId);
                var limit = schedule.IsShorterThanADay && !dropped && !hidden;
                if (limit)
                {
                    turn = turn.Where(s => !s.PublishesDaily || state.DailyShownOn.GetValueOrDefault(s.Id) != Today);
                }

                await TakeTurnAsync(turn, settings, cancellationToken, unseenDailyOnly: limit);
            }

            return;
        }

        var source = selected[0];
        var sameSource = !hidden && state.SourceId == source.Id;

        // Only a daily publisher needs asking before a change is due, unless changes are further apart than its pictures.
        if (sameSource && !due && (!source.PublishesDaily || schedule.IsLongerThanADay))
        {
            return;
        }

        var photos = await FetchAsync(source, settings, cancellationToken);
        if (source.PublishesDaily)
        {
            // Ids of a daily publisher are dates, so a stale copy of its list changes nothing.
            if (!sameSource || string.CompareOrdinal(photos[0].Id, state.NewestSeenId) > 0)
            {
                // Today's picture, or else one not shown before, so an older one isn't brought back day after day.
                var fresh = sameSource
                    ? photos.Where((p, i) => i == 0 || !state.History.Contains(Key(source, p)))
                    : photos;
                await ApplyAsync(source, fresh, photos[0].Id, cancellationToken, daily: true);
            }
        }
        else
        {
            await ApplyAsync(source, InOrder(source, photos, state), null, cancellationToken);
        }
    }

    /// <summary>Shows a different photo from the current source now.</summary>
    public Task NextAsync(CancellationToken cancellationToken = default) =>
        Locked(() => ShowNextAsync(cancellationToken), cancellationToken);

    private async Task ShowNextAsync(CancellationToken cancellationToken)
    {
        var settings = Settings.Load(SettingsPath);
        var selected = Selected(settings);
        var state = State;
        if (selected.Count > 1)
        {
            await TakeTurnAsync(InTurn(selected, state.SourceId), settings, cancellationToken);
            return;
        }

        var source = selected[0];
        var photos = await FetchAsync(source, settings, cancellationToken);

        if (!source.PublishesDaily)
        {
            await ApplyAsync(source, InOrder(source, photos, state), null, cancellationToken);
            return;
        }

        // Step back through the days, wrapping to the newest.
        var index = state.SourceId == source.Id ? photos.ToList().FindIndex(p => p.Id == state.PhotoId) : -1;
        // One no longer listed, such as a hidden one, steps back to the next older, or wraps to the newest.
        if (index < 0 && state.SourceId == source.Id)
        {
            var older = photos.ToList().FindIndex(p => string.CompareOrdinal(p.Id, state.PhotoId) < 0);
            index = older < 0 ? -1 : older - 1;
        }

        var newest = photos[0].Id;
        if (state.SourceId == source.Id && string.CompareOrdinal(state.NewestSeenId, newest) > 0)
        {
            newest = state.NewestSeenId!;
        }

        var rotated = Enumerable.Range(1, photos.Count).Select(step => photos[(index + step) % photos.Count]);
        await ApplyAsync(source, rotated, newest, cancellationToken);

        // Looking back past a picture that wouldn't download doesn't count it as seen.
        if (_failed.Contains(Key(source, photos[0])))
        {
            (State with { NewestSeenId = state.SourceId == source.Id ? state.NewestSeenId : State.PhotoId }).Save(_statePath);
        }
    }

    /// <summary>Whether <see cref="PreviousAsync"/> has a picture to show.</summary>
    public bool CanGoBack
    {
        get
        {
            var state = State;
            var hidden = LoadHidden();
            return state.Earlier.Any(p => CanShow(p, state, hidden));
        }
    }

    /// <summary>Shows the picture that was on screen before this one, if its file is still there.</summary>
    public Task PreviousAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var state = State;
        var earlier = state.Earlier.ToList();
        var hidden = LoadHidden();
        var index = earlier.FindLastIndex(p => CanShow(p, state, hidden));
        if (index < 0)
        {
            return;
        }

        var previous = earlier[index];
        var settings = Settings.Load(SettingsPath);
        await SetFileAsync(previous.FileName, settings.FillScreen, cancellationToken);

        // The outgoing picture isn't added, so going back again goes further back.
        var key = $"{previous.SourceId}:{previous.PhotoId}";
        var newestSeen = previous.SourceId == state.SourceId && string.CompareOrdinal(state.NewestSeenId, previous.NewestSeenId) > 0
            ? state.NewestSeenId
            : previous.NewestSeenId;
        new AppState
        {
            SourceId = previous.SourceId,
            PhotoId = previous.PhotoId,
            FileName = previous.FileName,
            HiddenKey = previous.HiddenKey,
            Title = previous.Title,
            Credit = previous.Credit,
            Description = previous.Description,
            InfoUrl = previous.InfoUrl,
            ChangedOn = Today,
            ChangedAt = _time.GetUtcNow(),
            DailyShownOn = state.DailyShownOn,
            NewestSeenId = newestSeen,
            History = state.History.Where(h => h != key).Append(key).TakeLast(HistoryLength).ToList(),
            Earlier = earlier.Take(index).ToList(),
            RestoredUnder = settings.Source,
        }.Save(_statePath);
        Prune();
    }, cancellationToken);

    private bool CanShow(ShownPhoto photo, AppState state, HashSet<string> hidden) =>
        photo?.FileName != state.FileName && IsDownloaded(photo) && !hidden.Contains(HiddenKey(photo));

    // The state file can be edited by hand, so only a bare name in the download folder counts.
    private bool IsDownloaded(ShownPhoto? photo) =>
        photo?.FileName is { Length: > 0 } name && Path.GetFileName(name) == name && File.Exists(Path.Combine(_cacheFolder, name));

    // Puts a downloaded picture on screen.
    private async Task SetFileAsync(string name, bool fill, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_cacheFolder, name);

        // Age counts from when a picture was last on screen, so mark the outgoing one as well as the new one.
        if (State.FileName is { } outgoing && File.Exists(Path.Combine(_cacheFolder, outgoing)))
        {
            File.SetLastWriteTimeUtc(Path.Combine(_cacheFolder, outgoing), _time.GetUtcNow().UtcDateTime);
        }

        File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);

        await _setter.SetAsync(path, fill, cancellationToken);
    }

    // The pictures to go back to once another one replaces what is on screen.
    private IReadOnlyList<ShownPhoto> Remember(AppState state, string replacement)
    {
        var earlier = state.Earlier.AsEnumerable();
        if (state is { SourceId: { } sourceId, PhotoId: { } photoId, FileName: { } name } && name != replacement)
        {
            earlier = earlier.Append(new ShownPhoto(sourceId, photoId, name, state.Title, state.Credit,
                state.Description, state.InfoUrl, state.NewestSeenId, state.HiddenKey));
        }

        var hidden = LoadHidden();
        return earlier.Where(p => IsDownloaded(p) && !hidden.Contains(HiddenKey(p))).TakeLast(HistoryLength).ToList();
    }

    /// <summary>Sets the current picture again, so a change to how it is shown takes effect.</summary>
    public Task ReapplyAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        if (State.FileName is { } name && Path.Combine(_cacheFolder, name) is var path && File.Exists(path))
        {
            await _setter.SetAsync(path, Settings.Load(SettingsPath).FillScreen, cancellationToken);
        }
    }, cancellationToken);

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

    /// <summary>Whether the picture is to be kept: the choice last asked for, even if it isn't saved yet.</summary>
    public bool KeepPicture
    {
        get
        {
            lock (_keepLock)
            {
                return _keepRequested ?? Settings.Load(SettingsPath).KeepPicture;
            }
        }
    }

    /// <summary>
    /// Keeps the picture on screen, or stops keeping it. Takes effect at once: <see cref="KeepPicture"/> says so and a
    /// scheduled change already under way leaves the picture alone, though the choice is only saved when that change
    /// is over.
    /// </summary>
    public async Task SetKeepPictureAsync(bool keep, CancellationToken cancellationToken = default)
    {
        lock (_keepLock)
        {
            _keepRequested = keep;
            _keepRequests++;
        }

        try
        {
            // The latest choice, not this call's own, so the order the waiting calls are let in doesn't matter.
            await UpdateSettingsAsync(s => s with { KeepPicture = _keepRequested ?? keep }, cancellationToken);
        }
        finally
        {
            lock (_keepLock)
            {
                // Once the last one is done, the saved setting says it.
                if (--_keepRequests == 0)
                {
                    _keepRequested = null;
                }
            }
        }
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

    private bool HasPicture(AppState state) =>
        state.FileName is { } name && File.Exists(Path.Combine(_cacheFolder, name));

    // In the order the sources are listed. Names nobody knows are ignored.
    private IReadOnlyList<IPhotoSource> Selected(Settings settings)
    {
        var ids = settings.SourceIds;
        var chosen = Sources.Where(s => ids.Contains(s.Id, StringComparer.OrdinalIgnoreCase)).ToList();
        return chosen.Count > 0 ? chosen : [Sources[0]];
    }

    // Starting with the one listed after the source on screen.
    private IEnumerable<IPhotoSource> InTurn(IReadOnlyList<IPhotoSource> selected, string? last)
    {
        var all = Sources.ToList();
        var after = all.FindIndex(s => s.Id == last);
        return selected.OrderBy(s => (all.IndexOf(s) - after - 1 + all.Count) % all.Count);
    }

    // Shows a picture from the first of these that has one, so one that is down or unset doesn't stop the rest.
    private async Task TakeTurnAsync(IEnumerable<IPhotoSource> turn, Settings settings, CancellationToken cancellationToken,
        bool unseenDailyOnly = false)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        foreach (var source in turn)
        {
            try
            {
                var photos = await FetchAsync(source, settings, cancellationToken);
                var history = State.History.ToList();

                // A daily publisher offers its newest unseen picture; the others, any unseen one.
                var candidates = source.PublishesDaily
                    ? photos.OrderBy(p => history.LastIndexOf(Key(source, p))).ToList()
                    : InOrder(source, photos, State);
                var today = source.PublishesDaily && !history.Contains(Key(source, photos[0]));
                if (unseenDailyOnly && source.PublishesDaily)
                {
                    // Only the feed's newest, not the newest that isn't hidden: older ones count as unseen again once
                    // they drop out of the history.
                    candidates = photos.Where(p => p.Id == _feedNewest[source.Id]).Where(p => !history.Contains(Key(source, p)) && !_unfit.Contains(Key(source, p))).ToList();
                    if (!candidates.Any())
                    {
                        // Nothing new is published yet, so this turn goes to the next source.
                        continue;
                    }
                }

                // Remembered, so that leaving only this source doesn't show its newest again.
                var newest = source.PublishesDaily ? photos[0].Id : null;
                await ApplyAsync(source, candidates, newest, cancellationToken, today);
                return;
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested && e is SourceException
                or HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException
                or System.Text.Json.JsonException or System.Xml.XmlException)
            {
                System.Diagnostics.Trace.TraceError($"{source.Name}: {e.Message}");
                failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
            }
        }

        failure?.Throw();
    }

    // Photos not shown recently in random order, then the ones shown longest ago.
    private static IEnumerable<Photo> InOrder(IPhotoSource source, IReadOnlyList<Photo> photos, AppState state)
    {
        var history = state.History.ToList();
        return photos.OrderBy(p => history.LastIndexOf(Key(source, p))).ThenBy(_ => Random.Shared.Next()).ToList();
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

    // Takes the first candidate that downloads and suits a desktop, so one bad picture doesn't block the rest.
    private async Task ApplyAsync(IPhotoSource source, IEnumerable<Photo> candidates, string? newestSeen,
        CancellationToken cancellationToken, bool daily = false)
    {
        (Photo Photo, string Path, long Pixels)? smaller = null;
        Exception? failure = null;
        var first = true;
        var missedNewest = false;
        var attempts = 0;
        foreach (var candidate in candidates.Where(p => !_unfit.Contains(Key(source, p)))
            .OrderBy(p => _failed.Contains(Key(source, p)) && !daily))
        {
            if (attempts++ >= Attempts)
            {
                break;
            }

            var photo = candidate;
            var newest = daily && first;
            first = false;
            string path;
            (int Width, int Height)? size;
            try
            {
                photo = await source.CompleteAsync(photo, cancellationToken);
                path = await FetchImageAsync(source, photo, cancellationToken);
                size = source.SkipsSmallPictures ? ImageSize.Read(path) : null;
            }
            catch (SourceException e) when (e.Unsuitable)
            {
                // Known without fetching the picture, or never going to work, so it costs no attempt.
                _unfit.Add(Key(source, candidate));
                failure = e;
                attempts--;
                continue;
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested &&
                e is SourceException or HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                _failed.Add(Key(source, photo));

                // With this source's picture already up, keep it and try today's again later. Moving on to an
                // older one would change the wallpaper on every tick for as long as today's can't be had.
                // A hidden picture is not one to keep, so then the older ones are tried.
                if (newest && State.SourceId == source.Id && !IsHidden(State))
                {
                    throw;
                }

                missedNewest |= newest;
                failure = e;
                continue;
            }

            _failed.Remove(Key(source, photo));
            // Enormous pictures are passed over too: they take too much memory to show.
            var shaped = size is var (w, h) && w >= h && w <= h * 2.5 && (long)w * h <= MaxPixels;
            var fullHd = shaped && size is { Width: >= 1920, Height: >= 1080 };
            if (!source.SkipsSmallPictures || (fullHd && (newest || size is { Width: >= 2560, Height: >= 1440 })))
            {
                await FinishAsync(photo, path);
                return;
            }

            // Full HD will do if nothing better turns up.
            if (fullHd)
            {
                var pixels = (long)size!.Value.Width * size.Value.Height;
                if (pixels > (smaller?.Pixels ?? 0))
                {
                    smaller = (photo, path, pixels);
                }
            }
            else
            {
                _unfit.Add(Key(source, photo));
                Discard(path);
            }
        }

        if (smaller is { } best)
        {
            await FinishAsync(best.Photo, best.Path);
            return;
        }

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }

        var state = State;
        if (daily && state.SourceId == source.Id)
        {
            // Nothing new suits the screen: keep what is there, and count today's as seen.
            // Between changes more than a day apart, the change stays due, so a newer picture isn't waited on for a week.
            var kept = state with { NewestSeenId = newestSeen, RestoredUnder = null };
            var longWait = new ChangeSchedule(Settings.Load(SettingsPath).ChangeHours).IsLongerThanADay;
            (longWait ? kept : kept with { ChangedOn = Today, ChangedAt = _time.GetUtcNow() }).Save(_statePath);
            return;
        }

        throw new SourceException($"{source.Name} has no large enough picture right now.");

        async Task FinishAsync(Photo photo, string path)
        {
            // If today's picture only failed to download, don't count it as seen, so it is tried again.
            var seen = missedNewest ? photo.Id : newestSeen;

            await ShowAsync(source, photo, path, seen, cancellationToken);
        }
    }

    // The picture on screen is never deleted, even if it wouldn't be chosen now.
    private void Discard(string path)
    {
        try
        {
            if (Path.GetFileName(path) != State.FileName)
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<string> FetchImageAsync(IPhotoSource source, Photo photo, CancellationToken cancellationToken)
    {
        var stem = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key(source, photo) + Version(photo))))[..16];
        var extension = photo.ImageUrl.AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
        var path = Path.Combine(_cacheFolder, $"{source.Id}-{stem}{extension}");

        if (!File.Exists(path))
        {
            Directory.CreateDirectory(_cacheFolder);
            await DownloadAsync(photo, path, cancellationToken);
        }

        return path;
    }

    private async Task ShowAsync(IPhotoSource source, Photo photo, string path, string? newestSeen, CancellationToken cancellationToken)
    {
        var key = Key(source, photo);
        var name = Path.GetFileName(path);

        // Asked to keep the picture while this one was downloading.
        if (_automatic && _keepRequested == true && HasPicture(State) && !IsHidden(State))
        {
            return;
        }

        await SetFileAsync(name, Settings.Load(SettingsPath).FillScreen, cancellationToken);

        var state = State;
        var history = state.History.Where(h => h != key).Append(key).TakeLast(HistoryLength).ToList();
        var dailyShownOn = new Dictionary<string, DateOnly>(state.DailyShownOn);
        // Only the feed's newest uses up a daily source's turn, and not as a repeat: today's may not be out yet.
        if (source.PublishesDaily && photo.Id == _feedNewest.GetValueOrDefault(source.Id) && !state.History.Contains(key))
        {
            dailyShownOn[source.Id] = Today;
        }

        new AppState
        {
            SourceId = source.Id,
            PhotoId = photo.Id,
            FileName = name,
            HiddenKey = HiddenKey(source, photo),
            Title = photo.Title,
            Credit = photo.Credit,
            Description = photo.Description,
            InfoUrl = photo.InfoUrl,
            ChangedOn = Today,
            ChangedAt = _time.GetUtcNow(),
            DailyShownOn = dailyShownOn,
            NewestSeenId = newestSeen,
            History = history,
            Earlier = Remember(state, name),
        }.Save(_statePath);
        Prune();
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
            // Headers first, so an oversized file is refused before it is fetched. The client's own timeout
            // then doesn't cover the body, so set one for the whole download.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(120));
            var response = await _http.GetAsync(photo.ImageUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!IsImage(response) && photo.FallbackUrl is not null)
            {
                response.Dispose();
                response = await _http.GetAsync(photo.FallbackUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            }

            using (response)
            {
                response.EnsureSuccessStatusCode();
                if (!StayedOnSite(photo.ImageUrl, response.RequestMessage?.RequestUri))
                {
                    throw new SourceException("The download was redirected elsewhere.");
                }

                if (!IsImage(response))
                {
                    throw new SourceException("The download is not an image.");
                }

                await SaveCappedAsync(response, temporary, timeout.Token);
            }
        }

        File.Move(temporary, path, overwrite: true);
    }

    // Counted while copying, since a server needn't say how long a file is.
    private static async Task SaveCappedAsync(HttpResponseMessage response, string path, CancellationToken cancellationToken)
    {
        var tooLarge = SourceException.NotSuitable("The picture is too large to download.");
        if (response.Content.Headers.ContentLength > MaxDownloadBytes)
        {
            throw tooLarge;
        }

        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = File.Create(path);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if ((total += read) > MaxDownloadBytes)
                {
                    throw tooLarge;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    // A redirect may move between hosts of one site, but not away from it.
    private static bool StayedOnSite(Uri asked, Uri? answered)
    {
        static string Site(Uri uri) => string.Join('.', uri.Host.Split('.').TakeLast(2));
        return answered is null || (answered.Scheme == Uri.UriSchemeHttps && Site(answered) == Site(asked));
    }

    private static bool IsImage(HttpResponseMessage response) =>
        response.IsSuccessStatusCode &&
        response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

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
