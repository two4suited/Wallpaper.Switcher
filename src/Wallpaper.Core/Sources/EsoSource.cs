using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Wallpaper.Core.Sources;

/// <summary>ESO's Picture of the Week, mostly observatories and the sky above them. CC BY 4.0.</summary>
public sealed partial class EsoSource(HttpClient http) : IPhotoSource
{
    private const string Feed = "https://www.eso.org/public/images/potw/feed/";

    public string Id => "eso";

    public string Name => "ESO picture of the week";

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        var text = await GetTextAsync(new Uri(Feed), cancellationToken);
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var photos = new List<Photo>();
        foreach (var item in XDocument.Load(reader).Descendants("item"))
        {
            // Some weeks are videos, which link elsewhere.
            if (Json.Https((string?)item.Element("link") ?? "", "eso.org") is not { } page ||
                ImagePage().Match(page.AbsolutePath) is not { Success: true } match)
            {
                continue;
            }

            var id = match.Groups[1].Value;
            var description = (string?)item.Element("description") ?? "";
            var end = description.IndexOf("</p>", StringComparison.OrdinalIgnoreCase);
            photos.Add(new Photo(id, Json.PlainText((string?)item.Element("title") ?? ""), "",
                new Uri($"https://cdn.eso.org/images/large/{id}.jpg"), page,
                Description: Json.PlainText(end < 0 ? description : description[..end])));
        }

        return photos;
    }

    /// <summary>The licence asks for the full credit, which only the picture's own page has.</summary>
    public async Task<Photo> CompleteAsync(Photo photo, CancellationToken cancellationToken = default)
    {
        var page = await GetTextAsync(photo.InfoUrl!, cancellationToken);
        // The page states the size, which saves downloading a picture that would be passed over.
        if (Size().Match(page) is { Success: true } size &&
            int.TryParse(size.Groups[1].Value, out var width) && int.TryParse(size.Groups[2].Value, out var height) &&
            (width < 1920 || height < 1080 || width < height || width > height * 2.5 || (long)width * height > 100_000_000))
        {
            throw SourceException.NotSuitable("This ESO picture doesn't suit a desktop.");
        }

        var credit = Json.PlainText(Credit().Match(page).Groups[1].Value);
        return credit.Length > 0
            ? photo with { Credit = credit + ", CC BY 4.0" }
            : throw new SourceException("ESO's page gives no credit for this picture.");
    }

    private async Task<string> GetTextAsync(Uri address, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(address, cancellationToken);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadAsStringAsync(cancellationToken)
            : throw SourceException.Answered(Name, response.StatusCode);
    }

    [GeneratedRegex("^/public/images/([A-Za-z0-9_-]+)/$")]
    private static partial Regex ImagePage();

    [GeneratedRegex(@"\b(\d{3,6})\s*x\s*(\d{3,6})\s*px\b")]
    private static partial Regex Size();

    [GeneratedRegex("<div class=\"credit\">(.*?)</div>", RegexOptions.Singleline)]
    private static partial Regex Credit();
}
