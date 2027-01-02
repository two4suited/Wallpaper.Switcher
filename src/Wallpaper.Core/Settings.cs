using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wallpaper.Core;

/// <summary>User settings, kept in a JSON file the user can edit.</summary>
public sealed record Settings
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The chosen photo source, or several separated by commas, which take turns.</summary>
    public string Source { get; init; } = "bing";

    [JsonIgnore]
    public IReadOnlyList<string> SourceIds =>
        (Source ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); // the file may say null

    public string NpsApiKey { get; init; } = "";

    public string PhotoFolder { get; init; } = "";

    /// <summary>Whether new versions are downloaded in the background.</summary>
    public bool AutoUpdate { get; init; } = true;

    /// <summary>Downloaded pictures not shown for this many days are deleted; 0 keeps them.</summary>
    public int CleanupDays { get; init; } = 7;

    /// <summary>Whether pictures cover the screen, cropped where the shapes differ, instead of showing all of each.</summary>
    public bool FillScreen { get; init; }

    /// <summary>Hours between wallpaper changes. A day or more counts in calendar days.</summary>
    public int ChangeHours { get; init; } = 24;

    /// <summary>Whether the picture on screen stays until the user asks for another.</summary>
    public bool KeepPicture { get; init; }

    /// <summary>Whether each display shows a different picture.</summary>
    public bool PicturePerDisplay { get; init; }

    /// <summary>Reads the file, or returns defaults if there is none. A broken file throws so it is never overwritten.</summary>
    public static Settings Load(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options) ?? new Settings() : new Settings();

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Replace the file in one step, so a crash can't leave the keys half written.
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, Options));
        File.Move(temporary, path, overwrite: true);
    }
}
