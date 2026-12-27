using System.Text.Json;

namespace Wallpaper.Core;

public static class BingFeed
{
    private static readonly Uri BaseUrl = new("https://www.bing.com");

    public static readonly Uri FeedUrl = new(BaseUrl, "/HPImageArchive.aspx?format=js&idx=0&n=8&mkt=en-US");

    /// <summary>Parses the feed, newest first. Entries that are incomplete or point off Bing are skipped.</summary>
    public static IReadOnlyList<BingImage> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("images", out var images) ||
            images.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("The feed has no image list.");
        }

        var result = new List<BingImage>();
        foreach (var image in images.EnumerateArray())
        {
            if (image.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var date = Text(image, "startdate");
            var urlBase = Text(image, "urlbase");
            var url = Text(image, "url");

            // The date becomes part of a file name, so accept digits only.
            if (date.Length != 8 || !date.All(char.IsAsciiDigit) ||
                BingUrl(urlBase + "_UHD.jpg") is not { } imageUrl ||
                BingUrl(url) is not { } fallbackUrl)
            {
                continue;
            }

            Uri? infoUrl = Uri.TryCreate(Text(image, "copyrightlink"), UriKind.Absolute, out var info)
                && info.Scheme == Uri.UriSchemeHttps ? info : null;

            result.Add(new BingImage(date, Text(image, "title"), Text(image, "copyright"), imageUrl, fallbackUrl, infoUrl));
        }

        return result;
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static Uri? BingUrl(string path) =>
        path.StartsWith('/') && Uri.TryCreate(BaseUrl, path, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.Host == BaseUrl.Host ? uri : null;
}
