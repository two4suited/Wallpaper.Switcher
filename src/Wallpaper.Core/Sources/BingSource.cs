using System.Text.Json;

namespace Wallpaper.Core.Sources;

public sealed class BingSource(HttpClient http) : IPhotoSource
{
    private static readonly Uri BaseUrl = new("https://www.bing.com");

    public string Id => "bing";

    public string Name => "Bing daily image";

    public bool PublishesDaily => true;

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUrl, "/HPImageArchive.aspx?format=js&idx=0&n=8&mkt=en-US"));
        using var document = await Json.GetAsync(http, request, Name, cancellationToken);
        return Parse(document.RootElement);
    }

    private static IReadOnlyList<Photo> Parse(JsonElement root)
    {
        var photos = new List<Photo>();
        foreach (var image in Json.Items(Json.Child(root, "images")))
        {
            var date = Json.Text(image, "startdate");
            if (date.Length != 8 || !date.All(char.IsAsciiDigit) ||
                BingUrl(Json.Text(image, "urlbase") + "_UHD.jpg") is not { } url ||
                BingUrl(Json.Text(image, "url")) is not { } fallback)
            {
                continue;
            }

            photos.Add(new Photo(date, Json.Text(image, "title"), Json.Text(image, "copyright"), url,
                Json.Https(Json.Text(image, "copyrightlink"), "bing.com"), fallback));
        }

        return photos;
    }

    private static Uri? BingUrl(string path) =>
        path.StartsWith('/') && Uri.TryCreate(BaseUrl, path, out var uri) ? Json.Https(uri.AbsoluteUri, "bing.com") : null;
}
