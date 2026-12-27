using System.Text.Json;
using System.Text.RegularExpressions;

namespace Wallpaper.Core.Sources;

/// <summary>Places on Earth photographed from the International Space Station, from NASA's image library.</summary>
public sealed partial class NasaStationSource(HttpClient http) : IPhotoSource
{
    private const long MaxOriginalBytes = 25_000_000;

    public string Id => "nasa-station";

    public string Name => "Earth from the space station";

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        // A random page of the search gives variety; history avoids repeats.
        var url = "https://images-api.nasa.gov/search?q=crew%20earth%20observations&media_type=image" +
            $"&page={Random.Shared.Next(1, 21)}";
        using var document = await Json.GetAsync(http, new HttpRequestMessage(HttpMethod.Get, url), Name, cancellationToken);
        return Parse(document.RootElement);
    }

    private static IReadOnlyList<Photo> Parse(JsonElement root)
    {
        var photos = new List<Photo>();
        foreach (var item in Json.Items(Json.Child(Json.Child(root, "collection"), "items")))
        {
            var data = Json.Items(Json.Child(item, "data")).FirstOrDefault();
            var id = Json.Text(data, "nasa_id");
            var description = Json.PlainText(Json.Text(data, "description"));

            // The crew's photos have these ids, but many show the station itself rather than places on Earth.
            // Anything marked as someone else's is left out.
            var about = Json.Text(data, "title") + " " + description;
            if (!id.StartsWith("iss", StringComparison.OrdinalIgnoreCase) || description.Contains('\u00a9') ||
                !about.Contains("Earth observation", StringComparison.OrdinalIgnoreCase) || Hardware().IsMatch(about))
            {
                continue;
            }

            var links = Json.Items(Json.Child(item, "links")).ToList();
            var original = links.FirstOrDefault(l => Json.Text(l, "rel") == "canonical");
            var width = Number(original, "width");
            var height = Number(original, "height");
            if (width < 2560 || height < 1440 || width < height)
            {
                continue;
            }

            var large = links.Select(l => Json.Text(l, "href")).FirstOrDefault(h => h.EndsWith("~large.jpg", StringComparison.Ordinal));
            var address = Number(original, "size") is > 0 and <= MaxOriginalBytes ? Json.Text(original, "href") : large ?? "";
            if (Json.Https(address, "nasa.gov") is not { } image)
            {
                continue;
            }

            var photographer = Json.Text(data, "photographer");
            photos.Add(new Photo(id, Json.Text(data, "title"), photographer.Length > 0 ? "NASA / " + photographer : "NASA", image,
                new Uri("https://images.nasa.gov/details/" + Uri.EscapeDataString(id)), Description: Caption().Replace(description, "")));
        }

        return photos;
    }

    [GeneratedRegex(@"\b(cube\s?sats?|spacewalk|cosmonauts?|module|soyuz|dragon|cygnus|canadarm2?|deploy\w*|pictured|supply vehicle|spacecraft)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Hardware();

    // Many captions open with the photo's id and date, which says nothing about the place.
    [GeneratedRegex(@"^\s*ISS\d[\w-]*\s*\([^)]*\)\s*-+\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Caption();

    private static long Number(JsonElement element, string name) =>
        Json.Child(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : 0;
}
