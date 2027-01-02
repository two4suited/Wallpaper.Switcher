using System.Text.Json;

namespace Wallpaper.Core;

// Pictures the user never wants to see again. They are only left out of the choice; no file is touched.
public sealed partial class WallpaperService
{
    private readonly string _hiddenPath;

    /// <summary>
    /// Hides a picture on screen for good, by default the first, and puts another in its place. The pictures on the
    /// other displays stay.
    /// </summary>
    public Task HideAsync(ShownPhoto? picture = null, CancellationToken cancellationToken = default)
    {
        // Read before waiting, so a change already under way doesn't get its new picture hidden instead.
        var chosen = picture ?? State.Shown.FirstOrDefault();
        return Locked(async () =>
        {
            if (chosen is null)
            {
                return;
            }

            var key = chosen.HiddenKey ?? await FindHiddenKeyAsync(chosen, cancellationToken);
            var hidden = LoadHidden();
            if (hidden.Add(key))
            {
                SaveHidden(hidden);
            }

            bool IsIt(ShownPhoto p) => p.SourceId == chosen.SourceId && p.PhotoId == chosen.PhotoId;

            // Nothing to go back to either, even if another picture has taken its place meanwhile. An entry
            // without a key is matched by its ids, since a folder picture's key can't be worked out from them.
            bool Gone(ShownPhoto p) => IsIt(p) && (p.HiddenKey is null || HiddenKeys.Instance.Equals(p.HiddenKey, key));

            var state = State;
            state = state with
            {
                Earlier = [.. state.Earlier.Select(e => Without(e, Gone)).OfType<ShownPhoto>()],
            };

            var settings = Settings.Load(SettingsPath);
            var displays = await DisplaysAsync(settings, cancellationToken);
            var shown = state.Shown.Take(displays).ToList();
            var index = shown.FindIndex(IsIt);
            if (index < 0)
            {
                state.Save(_statePath);
                return;
            }

            var left = shown.Where(p => !IsIt(p) && IsDownloaded(p) && !hidden.Contains(HiddenKey(p))).ToList();
            if (left.Count == 0)
            {
                // Kept with the state, so a failure to move on is retried by the next refresh.
                (index == 0 ? state with { HiddenKey = key, More = [] } : state).Save(_statePath);
                await ShowNextAsync(cancellationToken);
                return;
            }

            await FillAsync(left, displays, FillOrder(settings, chosen.SourceId), settings, false, cancellationToken);

            // The replacement goes where the hidden one was, so the other displays don't change.
            if (left.Count == displays)
            {
                var replacement = left[displays - 1];
                left.RemoveAt(displays - 1);
                left.Insert(index, replacement);
            }

            // Off the screen even when nothing could be fetched: the others repeat until something can.
            state.Save(_statePath);
            SaveAdjusted(left);
            _unset = true;
            await SetScreenAsync(left, settings, cancellationToken);
            Prune();
        }, cancellationToken);
    }

    // An entry to go back to, without the pictures that match. Null when none are left.
    private static ShownPhoto? Without(ShownPhoto? entry, Func<ShownPhoto, bool> matches)
    {
        if (entry is null)
        {
            return null;
        }

        List<ShownPhoto> left = [.. new[] { entry }.Concat(entry.More ?? []).Where(p => p is not null && !matches(p))];
        return left.Count == 0 ? null : left[0] with { More = left.Count > 1 ? [.. left.Skip(1)] : null };
    }

    /// <summary>Lets every hidden picture be chosen again, and returns how many there were.</summary>
    public async Task<int> ClearHiddenAsync(CancellationToken cancellationToken = default)
    {
        var count = 0;
        await Locked(() =>
        {
            count = LoadHidden().Count;
            File.Delete(_hiddenPath);
            return Task.CompletedTask;
        }, cancellationToken);
        return count;
    }

    // A local file goes by its path: another folder may hold a different picture of the same name.
    private static string HiddenKey(IPhotoSource source, Photo photo) =>
        photo.ImageUrl.IsFile ? $"{source.Id}:{photo.ImageUrl.LocalPath}" : Key(source, photo);

    private static string HiddenKey(ShownPhoto? photo) => photo?.HiddenKey ?? $"{photo?.SourceId}:{photo?.PhotoId}";

    // For a picture shown by a version that didn't save its key.
    private async Task<string> FindHiddenKeyAsync(ShownPhoto shown, CancellationToken cancellationToken)
    {
        var fallback = $"{shown.SourceId}:{shown.PhotoId}";

        // Only the user's folder goes by anything but the id, and listing it needs no network.
        if (shown.SourceId != "folder" || Sources.FirstOrDefault(s => s.Id == shown.SourceId) is not { } source)
        {
            return fallback;
        }

        try
        {
            var photos = await source.GetPhotosAsync(Settings.Load(SettingsPath), cancellationToken);
            return photos.FirstOrDefault(p => p.Id == shown.PhotoId) is { } photo ? HiddenKey(source, photo) : fallback;
        }
        catch (Exception e) when (e is SourceException or IOException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }

    private bool IsHidden(AppState state) =>
        state.PhotoId is not null && LoadHidden().Contains(state.HiddenKey ?? $"{state.SourceId}:{state.PhotoId}");

    // A source's pictures, without the hidden ones.
    private async Task<IReadOnlyList<Photo>> FetchAsync(IPhotoSource source, Settings settings, CancellationToken cancellationToken)
    {
        var photos = await source.GetPhotosAsync(settings, cancellationToken);
        if (photos.Count == 0)
        {
            throw new SourceException($"{source.Name} has no usable photos.");
        }

        _feedNewest[source.Id] = photos[0].Id;
        var hidden = LoadHidden();
        var left = photos.Where(p => !hidden.Contains(HiddenKey(source, p))).ToList();
        return left.Count > 0 ? left : throw new SourceException($"{source.Name} has only hidden pictures right now.");
    }

    private HashSet<string> LoadHidden()
    {
        try
        {
            return File.Exists(_hiddenPath)
                ? new HashSet<string>(JsonSerializer.Deserialize<string[]>(File.ReadAllText(_hiddenPath)) ?? [], HiddenKeys.Instance)
                : new HashSet<string>(HiddenKeys.Instance);
        }
        catch (JsonException e)
        {
            // A damaged list mustn't stop the wallpaper; a copy is kept, since the next hide replaces it.
            System.Diagnostics.Trace.TraceError($"The hidden list can't be read: {e.Message}");
            File.Copy(_hiddenPath, _hiddenPath + ".bak", overwrite: true);
            return new HashSet<string>(HiddenKeys.Instance);
        }
    }

    private void SaveHidden(HashSet<string> hidden)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_hiddenPath)!);
        // Replaced in one step, so a crash can't lose the list.
        File.WriteAllText(_hiddenPath + ".tmp", JsonSerializer.Serialize(hidden));
        File.Move(_hiddenPath + ".tmp", _hiddenPath, overwrite: true);
    }

    // Paths in the user's folder ignore case, as Windows and macOS usually do. A source's ids don't.
    private sealed class HiddenKeys : IEqualityComparer<string>
    {
        public static readonly HiddenKeys Instance = new();

        public bool Equals(string? x, string? y) => Comparer(x).Equals(x, y);

        public int GetHashCode(string key) => Comparer(key).GetHashCode(key);

        private static StringComparer Comparer(string? key) =>
            key?.StartsWith("folder:", StringComparison.OrdinalIgnoreCase) == true ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    }
}
