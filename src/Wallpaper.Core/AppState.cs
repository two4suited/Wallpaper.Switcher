using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wallpaper.Core;

/// <summary>A picture that was on screen, with what is needed to show it again.</summary>
public sealed record ShownPhoto(string SourceId, string PhotoId, string FileName, string Title, string Credit,
    string Description, Uri? InfoUrl, string? NewestSeenId, string? HiddenKey = null,
    IReadOnlyList<ShownPhoto>? More = null);

/// <summary>What is on screen now and what has been shown before.</summary>
public sealed record AppState
{
    public string? SourceId { get; init; }

    public string? PhotoId { get; init; }

    public string? FileName { get; init; }

    /// <summary>What hiding this picture records. Missing in a state saved by an older version.</summary>
    public string? HiddenKey { get; init; }

    public string Title { get; init; } = "";

    public string Credit { get; init; } = "";

    public string Description { get; init; } = "";

    public Uri? InfoUrl { get; init; }

    public DateOnly? ChangedOn { get; init; }

    /// <summary>When the wallpaper last changed, for intervals shorter than a day.</summary>
    public DateTimeOffset? ChangedAt { get; init; }

    /// <summary>The day each daily publisher last showed a picture not seen before, by source.</summary>
    public IReadOnlyDictionary<string, DateOnly> DailyShownOn
    {
        get;
        init => field = value ?? new Dictionary<string, DateOnly>(); // the file may say null
    } = new Dictionary<string, DateOnly>();

    public string? NewestSeenId { get; init; }

    /// <summary>Recently shown photos, oldest first.</summary>
    public IReadOnlyList<string> History { get; init; } = [];

    /// <summary>Pictures to go back to, oldest first.</summary>
    public IReadOnlyList<ShownPhoto> Earlier
    {
        get;
        init => field = value ?? []; // the file may say null
    } = [];

    /// <summary>With a picture per display, the ones besides the picture described above.</summary>
    public IReadOnlyList<ShownPhoto> More
    {
        get;
        init => field = value ?? []; // the file may say null
    } = [];

    /// <summary>The pictures that are up, in the order of the displays. Empty before the first change.</summary>
    [JsonIgnore]
    public IReadOnlyList<ShownPhoto> Shown => SourceId is null || PhotoId is null
        ? []
        : [new ShownPhoto(SourceId, PhotoId, FileName ?? "", Title, Credit, Description, InfoUrl, NewestSeenId, HiddenKey),
            .. More.Where(p => p is not null)];

    /// <summary>The same state with these pictures up instead. There must be at least one.</summary>
    public AppState Showing(IReadOnlyList<ShownPhoto> pictures)
    {
        var first = pictures[0];
        return this with
        {
            SourceId = first.SourceId,
            PhotoId = first.PhotoId,
            FileName = first.FileName,
            HiddenKey = first.HiddenKey,
            Title = first.Title,
            Credit = first.Credit,
            Description = first.Description,
            InfoUrl = first.InfoUrl,
            // What was seen of one source says nothing about another.
            NewestSeenId = first.SourceId == SourceId ? NewestSeenId : first.NewestSeenId,
            More = [.. pictures.Skip(1)],
        };
    }

    /// <summary>Set after going back: the source setting at that time. The picture then stays until a change is due.</summary>
    public string? RestoredUnder { get; init; }

    public static AppState Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<AppState>(File.ReadAllText(path)) ?? new AppState();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppState();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Replaced in one step: a half-written state would forget which picture is on screen.
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
