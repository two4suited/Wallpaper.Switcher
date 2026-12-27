using System.Globalization;
using System.Text.Json;

namespace Wallpaper.Core.Sources;

/// <summary>Recent Astronomy Pictures of the Day that carry no copyright notice.</summary>
public sealed class NasaSource(HttpClient http, TimeProvider? time = null) : IPhotoSource
{
    public string Id => "nasa";

    public string Name => "NASA picture of the day";

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        var key = string.IsNullOrWhiteSpace(settings.NasaApiKey) ? "DEMO_KEY" : settings.NasaApiKey.Trim();
        var start = (time ?? TimeProvider.System).GetUtcNow().AddDays(-90).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var url = $"https://api.nasa.gov/planetary/apod?start_date={start}&api_key={Uri.EscapeDataString(key)}";

        using var document = await Json.GetAsync(http, new HttpRequestMessage(HttpMethod.Get, url), Name, cancellationToken);
        return Parse(document.RootElement);
    }

    private static IReadOnlyList<Photo> Parse(JsonElement root)
    {
        var photos = new List<Photo>();
        foreach (var entry in Json.Items(root))
        {
            var date = Json.Text(entry, "date");
            var address = Json.Https(Json.Text(entry, "hdurl"), "nasa.gov") ?? Json.Https(Json.Text(entry, "url"), "nasa.gov");
            var extension = Path.GetExtension(address?.AbsolutePath ?? "").ToLowerInvariant();
            if (Json.Text(entry, "media_type") != "image" || Json.Text(entry, "copyright").Length > 0 ||
                address is null || extension is not (".jpg" or ".jpeg" or ".png"))
            {
                continue;
            }

            photos.Add(new Photo(date, Json.Text(entry, "title"), "NASA", address));
        }

        return photos;
    }
}
