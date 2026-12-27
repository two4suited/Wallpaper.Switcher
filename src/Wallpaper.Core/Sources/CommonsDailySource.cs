using System.Globalization;
using System.Text.Json;

namespace Wallpaper.Core.Sources;

/// <summary>Wikimedia Commons' Picture of the Day for the last two weeks.</summary>
public sealed class CommonsDailySource(HttpClient http, TimeProvider? time = null) : IPhotoSource
{
    private const int Days = 14;
    private const string Api = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2";
    private const string Template = "Template:Potd/";

    public string Id => "commons-daily";

    public string Name => "Wikimedia picture of the day";

    public bool PublishesDaily => true;

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        // Each day has a template naming its picture. Two requests cover them all, which keeps within the limits.
        var today = (time ?? TimeProvider.System).GetUtcNow().UtcDateTime.Date;
        var templates = Enumerable.Range(0, Days)
            .Select(i => Template + today.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var days = new Dictionary<string, string>();
        using (var document = await GetAsync($"&prop=images&imlimit=max&titles={Uri.EscapeDataString(string.Join('|', templates))}", cancellationToken))
        {
            foreach (var page in Json.Items(Json.Child(Json.Child(document.RootElement, "query"), "pages")))
            {
                var file = Json.Items(Json.Child(page, "images")).Select(i => Json.Text(i, "title"))
                    .FirstOrDefault(t => t.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || t.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase));
                var title = Json.Text(page, "title");
                if (file is not null && title.StartsWith(Template, StringComparison.Ordinal))
                {
                    days.TryAdd(file, title[Template.Length..].Replace("-", "", StringComparison.Ordinal));
                }
            }
        }

        if (days.Count == 0)
        {
            return [];
        }

        using var files = await GetAsync(CommonsSource.ImageQuery + $"&titles={Uri.EscapeDataString(string.Join('|', days.Keys))}", cancellationToken);
        return CommonsSource.Parse(files.RootElement)
            .Where(p => days.ContainsKey(p.Id))
            .Select(p => p with { Id = days[p.Id] })
            .OrderByDescending(p => p.Id, StringComparer.Ordinal)
            .ToList();
    }

    private Task<JsonDocument> GetAsync(string query, CancellationToken cancellationToken) =>
        Json.GetAsync(http, new HttpRequestMessage(HttpMethod.Get, Api + query), Name, cancellationToken);
}
