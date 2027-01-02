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
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
            try
            {
                await ChangeIfDueAsync(cancellationToken);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
            }

            // Also after a change that failed: what is already up may still need setting.
            try
            {
                await RepairAsync(cancellationToken);
            }
            catch (Exception e) when (failure is not null && !cancellationToken.IsCancellationRequested)
            {
                // The change's own failure is the one to report.
                System.Diagnostics.Trace.TraceError(e.Message);
            }

            failure?.Throw();
        }
        finally
        {
            _automatic = false;
        }
    }, cancellationToken);

    // A display added since, a picture gone from one, or a screen that couldn't be set.
    private async Task RepairAsync(CancellationToken cancellationToken)
    {
        var settings = Settings.Load(SettingsPath);
        if (await FitAsync(settings, retry: true, cancellationToken) || _unset)
        {
            var pictures = State.Shown.Where(IsDownloaded).ToList();
            if (pictures.Count > 0)
            {
                await SetScreenAsync(pictures, settings, cancellationToken);
            }
        }
    }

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
        if (!hidden && settings.KeepPicture && CanKeep(state, settings))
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
                await TakeLimitedTurnAsync(selected, state, hidden || dropped, settings, cancellationToken);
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
                await ApplyAsync(source, fresh, photos[0].Id, cancellationToken, daily: true, spare: photos);
            }
        }
        else
        {
            await ApplyAsync(source, InOrder(source, photos, state), null, cancellationToken);
        }
    }

    // A change the user didn't pick a picture for. More often than daily, a daily publisher gets one turn a day, so
    // the others fill the rest.
    private Task TakeLimitedTurnAsync(IReadOnlyList<IPhotoSource> selected, AppState state, bool mustReplace,
        Settings settings, CancellationToken cancellationToken)
    {
        var turn = InTurn(selected, state.SourceId);
        // With nothing shown yet there is no turn to have had.
        var limit = new ChangeSchedule(settings.ChangeHours).IsShorterThanADay && state.SourceId is not null;
        IEnumerable<IPhotoSource> lastResort = [];
        if (limit)
        {
            // A picture that has to go is replaced even if only a daily source's second turn can do it.
            if (mustReplace)
            {
                lastResort = turn.Where(s => s.PublishesDaily);
            }

            turn = turn.Where(s => !s.PublishesDaily || state.DailyShownOn.GetValueOrDefault(s.Id) != Today);
        }

        return TakeTurnAsync(turn, settings, cancellationToken, unseenDailyOnly: limit, lastResort);
    }

    /// <summary>Shows a different photo from the current source now.</summary>
    public Task NextAsync(CancellationToken cancellationToken = default) =>
        Locked(() => ShowNextAsync(cancellationToken), cancellationToken);

    private async Task ShowNextAsync(CancellationToken cancellationToken, bool hiding = false)
    {
        var settings = Settings.Load(SettingsPath);
        var selected = Selected(settings);
        var state = State;
        if (selected.Count > 1)
        {
            // Hiding only asks for the picture to go, so the daily limit still counts.
            await (hiding
                ? TakeLimitedTurnAsync(selected, state, true, settings, cancellationToken)
                : TakeTurnAsync(InTurn(selected, state.SourceId), settings, cancellationToken));
            return;
        }

        var source = selected[0];
        var photos = await FetchAsync(source, settings, cancellationToken);

        if (!source.PublishesDaily)
        {
            await ApplyAsync(source, InOrder(source, photos, state), null, cancellationToken);
            return;
        }

        // Step back through the days, wrapping to the newest. With several up, from the oldest of them.
        var displays = await DisplaysAsync(settings, cancellationToken) ?? 1;
        var up = state.Shown.Take(displays).Where(p => p.SourceId == source.Id).Select(p => p.PhotoId).ToHashSet();
        var from = up.Min(StringComparer.Ordinal);
        var index = state.SourceId == source.Id ? photos.ToList().FindIndex(p => p.Id == from) : -1;
        // One no longer listed, such as a hidden one, steps back to the next older, or wraps to the newest.
        if (index < 0 && state.SourceId == source.Id)
        {
            var older = photos.ToList().FindIndex(p => string.CompareOrdinal(p.Id, from) < 0);
            index = older < 0 ? -1 : older - 1;
        }

        var newest = photos[0].Id;
        if (state.SourceId == source.Id && string.CompareOrdinal(state.NewestSeenId, newest) > 0)
        {
            newest = state.NewestSeenId!;
        }

        // Those on screen go last, so every display changes while there are others.
        var rotated = Enumerable.Range(1, photos.Count).Select(step => photos[(index + step) % photos.Count])
            .OrderBy(p => up.Contains(p.Id));
        await ApplyAsync(source, rotated, newest, cancellationToken, spare: photos);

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
            bool perDisplay;
            try
            {
                perDisplay = Settings.Load(SettingsPath).PicturePerDisplay;
            }
            catch (System.Text.Json.JsonException)
            {
                perDisplay = false;
            }

            return state.Earlier.Any(p => CanShow(p, state, hidden, perDisplay));
        }
    }

    /// <summary>Shows what was on screen before this, as far as its files are still there.</summary>
    public Task PreviousAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var state = State;
        var earlier = state.Earlier.ToList();
        var hidden = LoadHidden();
        var settings = Settings.Load(SettingsPath);
        var index = earlier.FindLastIndex(p => CanShow(p, state, hidden, settings.PicturePerDisplay));
        if (index < 0)
        {
            return;
        }

        var pictures = Usable(earlier[index], hidden, settings.PicturePerDisplay);
        var previous = pictures[0];
        var displays = await DisplaysAsync(settings, cancellationToken) ?? 1;
        await SetScreenAsync(pictures, settings, cancellationToken);

        // The outgoing picture isn't added, so going back again goes further back.
        var history = state.History.ToList();
        foreach (var key in pictures.Select(p => $"{p.SourceId}:{p.PhotoId}"))
        {
            history.Remove(key);
            history.Add(key);
        }

        var newestSeen = previous.SourceId == state.SourceId && string.CompareOrdinal(state.NewestSeenId, previous.NewestSeenId) > 0
            ? state.NewestSeenId
            : previous.NewestSeenId;
        (new AppState
        {
            ChangedOn = Today,
            ChangedAt = _time.GetUtcNow(),
            DailyShownOn = state.DailyShownOn,
            History = history.TakeLast(HistoryLength).ToList(),
            Earlier = earlier.Take(index).ToList(),
            RestoredUnder = settings.Source,
        }.Showing(pictures) with { NewestSeenId = newestSeen }).Save(_statePath);

        // One from a time with fewer displays is filled now, not at some later check. Only once it is up, so that
        // nothing waits for the network.
        var restored = pictures.Count;
        await FillAsync(pictures, displays, FillOrder(settings, previous.SourceId), settings, false, cancellationToken);
        _unfilled = pictures.Count < displays ? Attempt(pictures, displays) : null;
        if (pictures.Count > restored)
        {
            SaveAdjusted(pictures);
            await SetScreenAsync(pictures, settings, cancellationToken);
        }

        Prune();
    }, cancellationToken);

    // The pictures of an entry that can still be shown.
    private List<ShownPhoto> Usable(ShownPhoto? entry, HashSet<string> hidden, bool perDisplay)
    {
        IEnumerable<ShownPhoto> all = entry is null ? [] : [entry, .. entry.More ?? []];
        var usable = all.Where(p => IsDownloaded(p) && !hidden.Contains(HiddenKey(p))).Take(perDisplay ? MaxDisplays : 1);
        return [.. usable];
    }

    private bool CanShow(ShownPhoto entry, AppState state, HashSet<string> hidden, bool perDisplay)
    {
        var pictures = Usable(entry, hidden, perDisplay);
        return pictures.Count > 0 && !pictures.Select(p => p.FileName).SequenceEqual(state.Shown.Select(p => p.FileName));
    }

    // The state file can be edited by hand, so only a bare name in the download folder counts.
    private bool IsDownloaded(ShownPhoto? photo) =>
        photo?.FileName is { Length: > 0 } name && Path.GetFileName(name) == name && File.Exists(Path.Combine(_cacheFolder, name));

    // Puts downloaded pictures on screen.
    private async Task SetScreenAsync(IReadOnlyList<ShownPhoto> pictures, Settings settings, CancellationToken cancellationToken)
    {
        var paths = pictures.Select(p => Path.Combine(_cacheFolder, p.FileName))
            .Take(settings.PicturePerDisplay ? _displays : 1).ToList();

        // Age counts from when a picture was last on screen, so mark the outgoing ones as well as the new ones.
        foreach (var path in State.Shown.Select(p => Path.Combine(_cacheFolder, p.FileName)).Where(File.Exists).Concat(paths))
        {
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
        }

        // Until it succeeds, so that a failure is retried by the next refresh.
        _unset = true;
        await (paths.Count == 1
            ? _setter.SetAsync(paths[0], settings.FillScreen, cancellationToken)
            : _setter.SetEachAsync(paths, settings.FillScreen, cancellationToken));
        // With the displays unknown, only one picture was set, so set them again later.
        _unset = _uncounted;
    }

    // What to go back to once other pictures replace what is on screen.
    private IReadOnlyList<ShownPhoto> Remember(AppState state, IReadOnlyList<ShownPhoto> replacement)
    {
        var earlier = state.Earlier.AsEnumerable();
        var shown = state.Shown;
        if (state.FileName is not null && shown.Count > 0
            && !shown.Select(p => p.FileName).SequenceEqual(replacement.Select(p => p.FileName)))
        {
            earlier = earlier.Append(shown[0] with { More = shown.Count > 1 ? [.. shown.Skip(1)] : null });
        }

        var hidden = LoadHidden();
        return earlier.Select(e => (Entry: e, Left: Usable(e, hidden, perDisplay: true))).Where(e => e.Left.Count > 0)
            .Select(e => e.Left[0] with { More = e.Left.Count > 1 ? [.. e.Left.Skip(1)] : null })
            .TakeLast(HistoryLength).ToList();
    }

    /// <summary>
    /// Sets what is up again, so a change to how it is shown, or to the displays, takes effect.
    /// </summary>
    public Task ReapplyAsync(CancellationToken cancellationToken = default) => Locked(async () =>
    {
        var settings = Settings.Load(SettingsPath);
        await FitAsync(settings, retry: false, cancellationToken);
        var pictures = State.Shown.Where(IsDownloaded).ToList();
        if (pictures.Count > 0)
        {
            await SetScreenAsync(pictures, settings, cancellationToken);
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

    private bool? KeepAskedFor
    {
        get
        {
            lock (_keepLock)
            {
                return _keepRequested;
            }
        }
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
            await UpdateSettingsAsync(s => s with { KeepPicture = KeepAskedFor ?? keep }, cancellationToken);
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

    /// <summary>
    /// Copies an image, by default the current one, to the favorites folder and returns the new path, or null if
    /// there is none.
    /// </summary>
    public string? SaveFavorite(ShownPhoto? picture = null)
    {
        var name = picture is null ? State.FileName : IsDownloaded(picture) ? picture.FileName : null;
        if (name is null || !File.Exists(Path.Combine(_cacheFolder, name)))
        {
            return null;
        }

        Directory.CreateDirectory(_favoritesFolder);
        var target = Path.Combine(_favoritesFolder, name);
        File.Copy(Path.Combine(_cacheFolder, name), target, overwrite: true);
        return target;
    }

    // With a picture per display, one that has gone missing is replaced by itself, so any left is enough.
    private bool CanKeep(AppState state, Settings settings)
    {
        if (!settings.PicturePerDisplay)
        {
            return state.FileName is { } name && File.Exists(Path.Combine(_cacheFolder, name)) && !IsHidden(state);
        }

        var hidden = LoadHidden();
        return state.Shown.Any(p => IsDownloaded(p) && !hidden.Contains(HiddenKey(p)));
    }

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
        bool unseenDailyOnly = false, IEnumerable<IPhotoSource>? lastResort = null)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        // The last resort is tried only when the turn showed nothing, and without the limit. A source that couldn't
        // even list its pictures isn't asked again.
        var unlisted = new HashSet<IPhotoSource>();
        var entries = turn.Select(s => (s, unseenDailyOnly))
            .Concat((lastResort ?? []).Where(s => !unlisted.Contains(s)).Select(s => (s, false)));
        foreach (var (source, limited) in entries)
        {
            var listed = false;
            try
            {
                var photos = await FetchAsync(source, settings, cancellationToken);
                listed = true;
                var candidates = Candidates(source, photos, limited);
                var today = source.PublishesDaily && !State.History.Contains(Key(source, photos[0]));
                if (limited && source.PublishesDaily && !candidates.Any())
                {
                    // Nothing new is published yet, so this turn goes to the next source.
                    continue;
                }

                // Remembered, so that leaving only this source doesn't show its newest again.
                var newest = source.PublishesDaily ? photos[0].Id : null;
                // The others fill any displays this one can't, in the same order.
                await ApplyAsync(source, candidates, newest, cancellationToken, today,
                    others: (limited == unseenDailyOnly ? turn : lastResort ?? []).SkipWhile(s => s != source).Skip(1)
                        .Where(s => !unlisted.Contains(s)),
                    spare: photos, unseenDailyOnly: limited);
                return;
            }
            catch (Exception e) when (IsSourceFailure(e, cancellationToken))
            {
                System.Diagnostics.Trace.TraceError($"{source.Name}: {e.Message}");
                failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
                if (!listed)
                {
                    unlisted.Add(source);
                }
            }
        }

        failure?.Throw();
    }

    // What a source offers for a change. A daily publisher offers its newest unseen picture; the others, any
    // unseen one.
    private IEnumerable<Photo> Candidates(IPhotoSource source, IReadOnlyList<Photo> photos, bool unseenDailyOnly)
    {
        if (!source.PublishesDaily)
        {
            return InOrder(source, photos, State);
        }

        var history = State.History.ToList();
        // Only the feed's newest, not the newest that isn't hidden: older ones count as unseen again once they
        // drop out of the history.
        return unseenDailyOnly
            ? photos.Where(p => p.Id == _feedNewest[source.Id]).Where(p => !history.Contains(Key(source, p)) && !_unfit.Contains(Key(source, p))).ToList()
            : photos.OrderBy(p => history.LastIndexOf(Key(source, p))).ToList();
    }

    private static bool IsSourceFailure(Exception e, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && e is SourceException or HttpRequestException or IOException
            or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException
            or System.Xml.XmlException;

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
        CancellationToken cancellationToken, bool daily = false, IEnumerable<IPhotoSource>? others = null,
        IReadOnlyList<Photo>? spare = null, bool unseenDailyOnly = false)
    {
        var (found, failure) = await PickAsync(source, candidates, daily, cancellationToken);
        if (found is { } pick)
        {
            // If today's picture only failed to download, don't count it as seen, so it is tried again.
            var seen = pick.MissedNewest ? pick.Photo.Id : newestSeen;
            var settings = Settings.Load(SettingsPath);
            var pictures = new List<ShownPhoto> { Describe(source, pick.Photo, pick.Path) with { NewestSeenId = seen } };
            var displays = await DisplaysAsync(settings, cancellationToken) ?? 1;
            if (displays > 1)
            {
                // First what this source offers, then other sources in turn, and only then the rest of its list,
                // such as the pictures of earlier days.
                await TakeAsync(pictures, displays, source, candidates, cancellationToken);
                await FillAsync(pictures, displays, others ?? [], settings, unseenDailyOnly, cancellationToken);
                await TakeAsync(pictures, displays, source, OldestLast(source, spare ?? []), cancellationToken);
            }

            await ShowAsync(pictures, settings, cancellationToken);
            return;
        }

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }

        var state = State;
        if (daily && state.SourceId == source.Id && !IsHidden(state))
        {
            // Nothing new suits the screen: keep what is there, and count today's as seen.
            // Between changes more than a day apart, the change stays due, so a newer picture isn't waited on for a week.
            var kept = state with { NewestSeenId = newestSeen, RestoredUnder = null };
            var longWait = new ChangeSchedule(Settings.Load(SettingsPath).ChangeHours).IsLongerThanADay;
            (longWait ? kept : kept with { ChangedOn = Today, ChangedAt = _time.GetUtcNow() }).Save(_statePath);
            return;
        }

        throw new SourceException($"{source.Name} has no large enough picture right now.");
    }

    // The first candidate that downloads and suits a desktop. Without one, the last thing that went wrong.
    private async Task<(Pick? Found, Exception? Failure)> PickAsync(IPhotoSource source, IEnumerable<Photo> candidates,
        bool daily, CancellationToken cancellationToken)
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
                return (new Pick(photo, path, missedNewest), null);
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

        return smaller is { } best ? (new Pick(best.Photo, best.Path, missedNewest), null) : (null, failure);
    }

    private sealed record Pick(Photo Photo, string Path, bool MissedNewest);

    // The picture on screen is never deleted, even if it wouldn't be chosen now.
    private void Discard(string path)
    {
        try
        {
            if (!OnScreenFiles(State).Contains(Path.GetFileName(path)))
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

    private async Task ShowAsync(IReadOnlyList<ShownPhoto> pictures, Settings settings, CancellationToken cancellationToken)
    {
        // Asked to keep the picture while this one was downloading.
        if (_automatic && KeepAskedFor == true && CanKeep(State, settings) && !IsHidden(State))
        {
            return;
        }

        await SetScreenAsync(pictures, settings, cancellationToken);

        var state = State;
        var (history, dailyShownOn) = Seen(state, pictures);
        new AppState
        {
            ChangedOn = Today,
            ChangedAt = _time.GetUtcNow(),
            DailyShownOn = dailyShownOn,
            History = history,
            Earlier = Remember(state, pictures),
        }.Showing(pictures).Save(_statePath);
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
