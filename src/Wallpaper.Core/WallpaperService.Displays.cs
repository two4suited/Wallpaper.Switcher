namespace Wallpaper.Core;

// A picture for each display. The pictures are kept in the order of the displays, and with the option off there is
// only ever one of them.
public sealed partial class WallpaperService
{
    // Enough for any desk, and few enough for a menu. Displays past these repeat pictures.
    public const int MaxDisplays = 8;

    // Set while the screen may not show what was saved, so that the next refresh sets it.
    private bool _unset;

    // Set when the displays couldn't be counted the last time.
    private bool _uncounted;

    // What could not be filled, so that setting the screen again doesn't ask the sources every time.
    private string? _unfilled;

    // As last asked. Pictures past these are kept for a display that comes back, but aren't on screen.
    private int _displays = MaxDisplays;

    /// <summary>The pictures on screen.</summary>
    public IReadOnlyList<ShownPhoto> OnScreen => [.. State.Shown.Take(_displays)];

    // Null when they can't be counted. There is then taken to be one, until they can.
    private async Task<int?> DisplaysAsync(Settings settings, CancellationToken cancellationToken)
    {
        _uncounted = false;
        if (!settings.PicturePerDisplay)
        {
            return _displays = 1;
        }

        try
        {
            return _displays = Math.Clamp(await _setter.CountDisplaysAsync(cancellationToken), 1, MaxDisplays);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            System.Diagnostics.Trace.TraceError($"The displays can't be counted: {e.Message}");
            _uncounted = true;
            _displays = 1;
            return null;
        }
    }

    // Includes those kept for a display that has gone, so cleaning up leaves them too.
    private static HashSet<string> OnScreenFiles(AppState state) =>
        [.. state.Shown.Select(p => p.FileName).Append(state.FileName ?? "")];

    // Makes the saved pictures match the option and the displays, without counting as a change. True if it did
    // anything, so the screen needs setting.
    private async Task<bool> FitAsync(Settings settings, bool retry, CancellationToken cancellationToken)
    {
        var counted = await DisplaysAsync(settings, cancellationToken);
        var state = State;
        var shown = state.Shown;
        if (!settings.PicturePerDisplay)
        {
            if (state.More.Count == 0)
            {
                return false;
            }

            _unset = true;
            (state with { More = [] }).Save(_statePath);
            return true;
        }

        // Not knowing the displays is no reason to change what is saved.
        if (counted is not { } displays)
        {
            return false;
        }

        var hidden = LoadHidden();
        bool Stays(ShownPhoto p) => IsDownloaded(p) && !hidden.Contains(HiddenKey(p));
        var left = shown.Where(Stays).ToList();
        // With none left, the next change replaces them.
        if (left.Count == 0)
        {
            return false;
        }

        var turn = retry || Attempt(left, displays) != _unfilled ? FillOrder(settings, left[0].SourceId) : [];
        var pictures = await RefillAsync(shown, Stays, displays, turn, settings, cancellationToken);
        _unfilled = pictures.Count < displays ? Attempt(pictures, displays) : null;
        if (pictures.SequenceEqual(shown))
        {
            return false;
        }

        _unset = true;
        SaveAdjusted(pictures);
        return true;
    }

    private static string Attempt(IReadOnlyList<ShownPhoto> pictures, int displays) =>
        $"{string.Join(',', pictures.Select(p => p.FileName))}:{displays}";

    // Takes out the pictures that can't stay, putting new ones where they were, and fills any display without one.
    // Those held for displays that are gone stay held, and move up only when nothing new can be had.
    private async Task<List<ShownPhoto>> RefillAsync(IReadOnlyList<ShownPhoto> shown, Func<ShownPhoto, bool> stays,
        int displays, IEnumerable<IPhotoSource> turn, Settings settings, CancellationToken cancellationToken)
    {
        var held = shown.Skip(displays).Where(stays).ToList();
        List<ShownPhoto> all = [.. shown.Where(stays)];
        var before = all.Count;
        await FillWithinLimitAsync(all, displays + held.Count, turn, settings, cancellationToken);
        var added = new Queue<ShownPhoto>(all.Skip(before));

        var pictures = new List<ShownPhoto>();
        for (var i = 0; i < displays; i++)
        {
            if (i < shown.Count && stays(shown[i]))
            {
                pictures.Add(shown[i]);
            }
            else if (added.TryDequeue(out var replacement))
            {
                pictures.Add(replacement);
            }
        }

        return [.. pictures, .. held];
    }

    // Fills under the same rule as a change: more often than daily, a daily source that has had its turn, or has
    // nothing new, fills only what no other source can.
    private async Task FillWithinLimitAsync(List<ShownPhoto> pictures, int count, IEnumerable<IPhotoSource> turn,
        Settings settings, CancellationToken cancellationToken)
    {
        if (!new ChangeSchedule(settings.ChangeHours).IsShorterThanADay)
        {
            await FillAsync(pictures, count, turn, settings, false, cancellationToken);
            return;
        }

        var dailyShownOn = State.DailyShownOn;
        var order = turn.ToList();
        var unlisted = new HashSet<IPhotoSource>();
        await FillAsync(pictures, count,
            order.Where(s => !s.PublishesDaily || dailyShownOn.GetValueOrDefault(s.Id) != Today),
            settings, true, cancellationToken, earlierDays: false, unlisted);
        await FillAsync(pictures, count, order.Where(s => s.PublishesDaily && !unlisted.Contains(s)),
            settings, false, cancellationToken);
    }

    // Saves other pictures for the same change.
    private void SaveAdjusted(IReadOnlyList<ShownPhoto> pictures)
    {
        var state = State;
        var added = pictures.Except(state.Shown).ToList();
        var (history, dailyShownOn) = Seen(state, added);
        (state.Showing(pictures) with { History = history, DailyShownOn = dailyShownOn }).Save(_statePath);
    }

    // The history and daily turns once these have been shown.
    private (List<string> History, Dictionary<string, DateOnly> DailyShownOn) Seen(AppState state, IReadOnlyList<ShownPhoto> pictures)
    {
        var history = state.History.ToList();
        var dailyShownOn = new Dictionary<string, DateOnly>(state.DailyShownOn);
        foreach (var picture in pictures)
        {
            var key = $"{picture.SourceId}:{picture.PhotoId}";
            // Only the feed's newest uses up a daily source's turn, and not as a repeat: today's may not be out yet.
            if (Sources.Any(s => s.Id == picture.SourceId && s.PublishesDaily)
                && picture.PhotoId == _feedNewest.GetValueOrDefault(picture.SourceId) && !state.History.Contains(key))
            {
                dailyShownOn[picture.SourceId] = Today;
            }

            history.Remove(key);
            history.Add(key);
        }

        return (history.TakeLast(HistoryLength).ToList(), dailyShownOn);
    }

    // The chosen sources, with this one first if it still is chosen.
    private IEnumerable<IPhotoSource> FillOrder(Settings settings, string sourceId)
    {
        var selected = Selected(settings);
        return selected.Any(s => s.Id == sourceId)
            ? selected.Where(s => s.Id == sourceId).Concat(InTurn(selected, sourceId).Where(s => s.Id != sourceId))
            : InTurn(selected, sourceId);
    }

    // Adds pictures from these sources in order until there are enough, asking each at most once. Those that
    // couldn't be listed are added to unlisted.
    private async Task FillAsync(List<ShownPhoto> pictures, int count, IEnumerable<IPhotoSource> turn, Settings settings,
        bool unseenDailyOnly, CancellationToken cancellationToken, bool earlierDays = true,
        ISet<IPhotoSource>? unlisted = null)
    {
        var listed = new List<(IPhotoSource Source, IReadOnlyList<Photo> Photos)>();
        foreach (var source in turn)
        {
            if (pictures.Count >= count)
            {
                return;
            }

            try
            {
                var photos = await FetchAsync(source, settings, cancellationToken);
                listed.Add((source, photos));
                await TakeAsync(pictures, count, source, Candidates(source, photos, unseenDailyOnly), cancellationToken);
            }
            catch (Exception e) when (IsSourceFailure(e, cancellationToken))
            {
                // The displays it would have filled get another source's, or repeat one.
                System.Diagnostics.Trace.TraceError($"{source.Name}: {e.Message}");
                if (!listed.Any(l => l.Source == source))
                {
                    unlisted?.Add(source);
                }
            }
        }

        // Not enough that is new, so earlier days will do.
        foreach (var (source, photos) in listed.Where(l => earlierDays || !l.Source.PublishesDaily))
        {
            await TakeAsync(pictures, count, source, OldestLast(source, photos), cancellationToken);
        }
    }

    // Adds different pictures from these, as far as they go. One that fails is passed over.
    private async Task TakeAsync(List<ShownPhoto> pictures, int count, IPhotoSource source, IEnumerable<Photo> candidates,
        CancellationToken cancellationToken)
    {
        while (pictures.Count < count)
        {
            var taken = pictures.Where(p => p.SourceId == source.Id).Select(p => p.PhotoId).ToHashSet();
            var (found, _) = await PickAsync(source, candidates.Where(p => !taken.Contains(p.Id)), false, cancellationToken);
            if (found is null)
            {
                return;
            }

            pictures.Add(Describe(source, found.Photo, found.Path));
        }
    }

    // Unseen ones in the order listed, then the ones shown longest ago.
    private IEnumerable<Photo> OldestLast(IPhotoSource source, IReadOnlyList<Photo> photos)
    {
        var history = State.History.ToList();
        return photos.OrderBy(p => history.LastIndexOf(Key(source, p))).ToList();
    }

    private static ShownPhoto Describe(IPhotoSource source, Photo photo, string path) => new(source.Id, photo.Id,
        Path.GetFileName(path), photo.Title, photo.Credit, photo.Description, photo.InfoUrl, null, HiddenKey(source, photo));
}
