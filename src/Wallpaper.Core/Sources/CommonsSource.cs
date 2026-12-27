using System.Text.Json;

namespace Wallpaper.Core.Sources;

/// <summary>Featured landscape photos from Wikimedia Commons.</summary>
public sealed class CommonsSource(HttpClient http) : IPhotoSource
{
    private static readonly string[] Categories = ["mountains", "coasts", "islands", "volcanoes"];

    public string Id => "commons";

    public string Name => "Wikimedia Commons";

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        // One category per request keeps the load light; history avoids repeats.
        var category = Categories[Random.Shared.Next(Categories.Length)];
        var url = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2" +
            $"&generator=categorymembers&gcmtitle=Category:Featured_pictures_of_{category}&gcmtype=file&gcmlimit=50" +
            "&prop=imageinfo&iiprop=url%7Csize%7Cmime%7Cextmetadata&iiurlwidth=3840" +
            "&iiextmetadatafilter=Artist%7CLicenseShortName";

        using var document = await Json.GetAsync(http, new HttpRequestMessage(HttpMethod.Get, url), Name, cancellationToken);
        return Parse(document.RootElement);
    }

    private static IReadOnlyList<Photo> Parse(JsonElement root)
    {
        var photos = new List<Photo>();
        foreach (var page in Json.Items(Json.Child(Json.Child(root, "query"), "pages")))
        {
            var info = Json.Items(Json.Child(page, "imageinfo")).FirstOrDefault();
            if (Json.Text(info, "mime") != "image/jpeg" ||
                !Json.Child(info, "width").TryGetNumber(out var width) ||
                !Json.Child(info, "height").TryGetNumber(out var height) ||
                width < 1920 || width < height ||
                Json.Https(Json.Text(info, "thumburl"), "wikimedia.org") is not { } image)
            {
                continue;
            }

            var metadata = Json.Child(info, "extmetadata");
            var artist = Json.PlainText(Json.Text(Json.Child(metadata, "Artist"), "value"));
            var license = Json.Text(Json.Child(metadata, "LicenseShortName"), "value");
            var title = Json.Text(page, "title");
            title = Path.GetFileNameWithoutExtension(title.StartsWith("File:", StringComparison.Ordinal) ? title[5..] : title);

            photos.Add(new Photo(Json.Text(page, "title"), title,
                string.Join(", ", new[] { artist, license }.Where(s => s.Length > 0)),
                image, Json.Https(Json.Text(info, "descriptionurl"), "wikimedia.org")));
        }

        return photos;
    }
}

file static class NumberExtensions
{
    public static bool TryGetNumber(this JsonElement element, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }
}
