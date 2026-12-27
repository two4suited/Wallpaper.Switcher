using System.Net;
using Wallpaper.Core;
using Wallpaper.Core.Sources;

namespace Wallpaper.Core.Tests;

public class SourceTests
{
    private static HttpClient Returns(string json) =>
        new(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) }));

    [Fact]
    public async Task Bing_skips_entries_that_point_elsewhere()
    {
        var json = """
            {"images":[
              {"startdate":"20261226","title":"T","copyright":"C","urlbase":"/th?id=a","url":"/th?id=a.jpg"},
              {"startdate":"20261225","urlbase":"//example.com/x","url":"//example.com/x"},
              {"startdate":"../../ab","urlbase":"/a","url":"/a"}]}
            """;

        var photo = Assert.Single(await new BingSource(Returns(json)).GetPhotosAsync(new Settings()));

        Assert.Equal("https://www.bing.com/th?id=a_UHD.jpg", photo.ImageUrl.AbsoluteUri);
    }

    [Fact]
    public async Task Commons_keeps_large_landscape_jpegs_with_credit()
    {
        var json = """
            {"query":{"pages":[
              {"title":"File:Peak.jpg","imageinfo":[{"mime":"image/jpeg","width":6000,"height":4000,
                "thumburl":"https://upload.wikimedia.org/a/Peak.jpg","descriptionurl":"https://commons.wikimedia.org/wiki/File:Peak.jpg",
                "extmetadata":{"Artist":{"value":"<a href=\"x\">Ann &amp; Bo</a>"},"LicenseShortName":{"value":"CC BY-SA 4.0"}}}]},
              {"title":"File:Tall.jpg","imageinfo":[{"mime":"image/jpeg","width":3000,"height":4000,"thumburl":"https://upload.wikimedia.org/a/Tall.jpg"}]}
            ]}}
            """;

        var photo = Assert.Single(await new CommonsSource(Returns(json)).GetPhotosAsync(new Settings()));

        Assert.Equal("Peak", photo.Title);
        Assert.Equal("Ann & Bo, CC BY-SA 4.0", photo.Credit);
    }

    [Fact]
    public async Task Nps_needs_a_key_and_keeps_only_its_own_photos()
    {
        var json = """
            {"data":[{"fullName":"Park","url":"https://www.nps.gov/x/index.htm","images":[
              {"credit":"NPS Photo","title":"Ours","url":"https://www.nps.gov/a.jpg"},
              {"credit":"© Someone","title":"Theirs","url":"https://www.nps.gov/b.jpg"}]}]}
            """;
        var source = new NpsSource(Returns(json));

        await Assert.ThrowsAsync<SourceException>(() => source.GetPhotosAsync(new Settings()));
        var photo = Assert.Single(await source.GetPhotosAsync(new Settings { NpsApiKey = "k" }));

        Assert.Equal("Park: Ours", photo.Title);
    }

    [Fact]
    public async Task Nasa_reads_pictures_newest_first_with_their_credit()
    {
        var xml = """
            <rss xmlns:apod="https://science.nasa.gov/apod/"><channel>
              <item><title>Older</title><pubDate>Thu, 24 Dec 2026 05:05:00 +0000</pubDate>
                <apod:hdurl>https://assets.science.nasa.gov/a.jpg</apod:hdurl></item>
              <item><title>Newer</title><link>https://science.nasa.gov/x/</link><pubDate>Fri, 25 Dec 2026 05:05:00 +0000</pubDate>
                <apod:hdurl>https://assets.science.nasa.gov/b.jpg</apod:hdurl>
                <apod:credit><![CDATA[<a href="x">Ann &amp; Bo</a>]]></apod:credit></item>
              <item><title>Video</title><pubDate>Sat, 26 Dec 2026 05:05:00 +0000</pubDate></item>
              <item><title>Elsewhere</title><pubDate>Sat, 26 Dec 2026 05:05:00 +0000</pubDate>
                <apod:hdurl>https://example.com/c.jpg</apod:hdurl></item>
            </channel></rss>
            """;

        var photos = await new NasaSource(Returns(xml)).GetPhotosAsync(new Settings());

        Assert.Equal(["20261225", "20261224"], photos.Select(p => p.Id));
        Assert.Equal("Ann & Bo", photos[0].Credit);
        Assert.Equal("https://science.nasa.gov/x/", photos[0].InfoUrl?.AbsoluteUri);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    public async Task A_refusal_says_whether_it_is_temporary(HttpStatusCode status, bool temporary)
    {
        var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(status)));

        var error = await Assert.ThrowsAsync<SourceException>(() => new BingSource(http).GetPhotosAsync(new Settings()));

        Assert.Equal(temporary, error.Temporary);
    }

    [Fact]
    public async Task Nps_sends_its_key_in_a_header_only()
    {
        HttpRequestMessage? sent = null;
        var http = new HttpClient(new FakeHandler(request =>
        {
            sent = request;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }));

        await new NpsSource(http).GetPhotosAsync(new Settings { NpsApiKey = "secret" });

        Assert.Equal("secret", Assert.Single(sent!.Headers.GetValues("X-Api-Key")));
        Assert.DoesNotContain("secret", sent.RequestUri!.AbsoluteUri);
    }

    [Theory]
    [InlineData("relative/folder")]
    [InlineData("/no/such/folder/here")]
    public async Task Folder_reports_a_bad_path_without_creating_it(string path)
    {
        await Assert.ThrowsAsync<SourceException>(() =>
            new FolderSource("unused").GetPhotosAsync(new Settings { PhotoFolder = path }));

        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task Folder_lists_pictures()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "a.JPG"), [1]);
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "x");
            File.WriteAllBytes(Path.Combine(folder, "._a.jpg"), [1]);

            var photo = Assert.Single(await new FolderSource(folder).GetPhotosAsync(new Settings()));

            Assert.True(photo.ImageUrl.IsFile);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
