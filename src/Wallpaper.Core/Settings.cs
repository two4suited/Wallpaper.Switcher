using System.Text.Json;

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

    public string Source { get; init; } = "bing";

    public string NpsApiKey { get; init; } = "";

    public string NasaApiKey { get; init; } = "";

    public string PhotoFolder { get; init; } = "";

    /// <summary>Reads the file, or returns defaults if there is none. A broken file throws so it is never overwritten.</summary>
    public static Settings Load(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options) ?? new Settings() : new Settings();

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}
