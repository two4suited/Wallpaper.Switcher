using System.Text.Json;

namespace Wallpaper.Core.Sources;

/// <summary>Park photos credited to the National Park Service.</summary>
public sealed class NpsSource(HttpClient http) : IPhotoSource
{
    public string Id => "nps";

    public string Name => "National Park Service";

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.NpsApiKey))
        {
            throw new SourceException("Add your National Park Service key in settings.");
        }

        // There are a few hundred parks; a random page gives variety.
        var url = $"https://developer.nps.gov/api/v1/parks?limit=50&start={Random.Shared.Next(9) * 50}";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("X-Api-Key", settings.NpsApiKey.Trim());

        using var document = await Json.GetAsync(http, request, Name, cancellationToken);
        return Parse(document.RootElement);
    }

    private static IReadOnlyList<Photo> Parse(JsonElement root)
    {
        var photos = new List<Photo>();
        foreach (var park in Json.Items(Json.Child(root, "data")))
        {
            var page = Json.Https(Json.Text(park, "url"), "nps.gov");
            foreach (var image in Json.Items(Json.Child(park, "images")))
            {
                var credit = Json.Text(image, "credit");

                // Only the Park Service's own work can be assumed public domain.
                if (!credit.Contains("NPS", StringComparison.Ordinal) || credit.Contains('©') ||
                    Json.Https(Json.Text(image, "url"), "nps.gov") is not { } address ||
                    Path.GetExtension(address.AbsolutePath).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png"))
                {
                    continue;
                }

                photos.Add(new Photo(address.AbsolutePath, $"{Json.Text(park, "fullName")}: {Json.Text(image, "title")}", credit, address, page,
                    Description: Json.PlainText(Json.Text(image, "caption") is { Length: > 0 } caption ? caption : Json.Text(image, "altText"))));
            }
        }

        return photos;
    }
}
