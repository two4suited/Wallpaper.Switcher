using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Wallpaper.Core.Sources;

/// <summary>NASA's Astronomy Picture of the Day, read from its public feed.</summary>
public sealed class NasaSource(HttpClient http) : IPhotoSource
{
    private const string Feed = "https://science.nasa.gov/feed/apod-basic/";
    private static readonly XNamespace Apod = "https://science.nasa.gov/apod/";

    public string Id => "nasa";

    public string Name => "NASA picture of the day";

    public bool PublishesDaily => true;

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync(Feed, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw SourceException.Answered(Name, response.StatusCode);
        }

        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return Parse(XDocument.Load(reader));
    }

    private static string Explanation(string html)
    {
        var text = Json.PlainText(html);
        return text.StartsWith("Explanation:", StringComparison.Ordinal) ? text["Explanation:".Length..].Trim() : text;
    }

    private static IReadOnlyList<Photo> Parse(XDocument feed)
    {
        var photos = new List<Photo>();
        foreach (var item in feed.Descendants("item"))
        {
            // Videos and other media have no picture address.
            var address = Json.Https((string?)item.Element(Apod + "hdurl") ?? "", "nasa.gov");
            var extension = Path.GetExtension(address?.AbsolutePath ?? "").ToLowerInvariant();
            if (address is null || extension is not (".jpg" or ".jpeg" or ".png") ||
                !DateTimeOffset.TryParse((string?)item.Element("pubDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var published))
            {
                continue;
            }

            // Many pictures belong to people outside NASA, so show the credit the feed gives.
            var credit = Json.PlainText((string?)item.Element(Apod + "credit") ?? "");
            photos.Add(new Photo(published.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                Json.PlainText((string?)item.Element("title") ?? ""), credit, address,
                Json.Https((string?)item.Element("link") ?? "", "nasa.gov"),
                Description: Explanation((string?)item.Element(Apod + "explanation") ?? "")));
        }

        return photos.OrderByDescending(p => p.Id, StringComparer.Ordinal).ToList();
    }
}
