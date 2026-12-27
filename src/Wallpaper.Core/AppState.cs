using System.Text.Json;

namespace Wallpaper.Core;

/// <summary>What is on screen now, and the newest feed image seen so far.</summary>
public sealed record AppState(string? CurrentDate = null, string? NewestSeenDate = null)
{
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

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));
}
