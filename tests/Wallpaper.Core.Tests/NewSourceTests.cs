using System.Net;
using System.Text.Json;
using Wallpaper.Core;
using Wallpaper.Core.Sources;

namespace Wallpaper.Core.Tests;

public class NewSourceTests
{
    private static HttpClient Returns(Func<HttpRequestMessage, string> body) =>
        new(new FakeHandler(r => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body(r)) }));

    [Fact]
    public async Task Eso_skips_videos_and_looks_up_the_credit_of_the_chosen_picture()
    {
        var feed = """
            <rss><channel>
              <item><title>Film</title><link>https://www.eso.org/public/videos/potw2650a/</link></item>
              <item><title>Laser</title><link>https://www.eso.org/public/images/potw2649a/</link>
                <description>&lt;p&gt;A laser.&lt;/p&gt;&lt;p&gt;More.&lt;/p&gt;</description></item>
            </channel></rss>
            """;
        var source = new EsoSource(Returns(r => r.RequestUri!.AbsolutePath.EndsWith("feed/")
            ? feed : """<div class="credit"><p>ESO/C. Fruck</p></div>"""));

        var photo = Assert.Single(await source.GetPhotosAsync(new Settings(), TestContext.Current.CancellationToken));

        Assert.Equal("A laser.", photo.Description);
        Assert.Equal("https://cdn.eso.org/images/large/potw2649a.jpg", photo.ImageUrl.AbsoluteUri);
        Assert.Equal("ESO/C. Fruck, CC BY 4.0", (await source.CompleteAsync(photo)).Credit);
    }

    [Theory]
    [InlineData("2964 x 4000 px")]
    [InlineData("28871 x 13063 px")]
    public async Task Eso_refuses_a_picture_by_the_size_on_its_page(string size)
    {
        var source = new EsoSource(Returns(_ => $"<td>{size}</td><div class=\"credit\">ESO</div>"));

        var error = await Assert.ThrowsAsync<SourceException>(() => source.CompleteAsync(
            new Photo("a", "", "", new Uri("https://cdn.eso.org/a.jpg"), new Uri("https://www.eso.org/public/images/a/"))));

        Assert.True(error.Unsuitable);
    }

    [Fact]
    public async Task Commons_daily_dates_each_picture_newest_first()
    {
        var days = """
            {"query":{"pages":[
              {"title":"Template:Potd/2026-12-25","images":[{"title":"File:Old.jpg"}]},
              {"title":"Template:Potd/2026-12-26","images":[{"title":"File:New.jpg"}]}]}}
            """;
        static object Page(string name) => new
        {
            title = $"File:{name}.jpg",
            imageinfo = new[]
            {
                new
                {
                    mime = "image/jpeg", width = 3000, height = 2000, thumburl = $"https://upload.wikimedia.org/{name}.jpg",
                    extmetadata = new { Artist = new { value = "Ann" } },
                },
            },
        };
        var files = JsonSerializer.Serialize(new { query = new { pages = new[] { Page("Old"), Page("New") } } });
        var source = new CommonsDailySource(Returns(r => r.RequestUri!.Query.Contains("prop=images&") ? days : files), new FakeClock());

        var photos = await source.GetPhotosAsync(new Settings(), TestContext.Current.CancellationToken);

        Assert.Equal(["20261226", "20261225"], photos.Select(p => p.Id));
        Assert.Equal("Ann", photos[0].Credit);
    }

    [Fact]
    public async Task Station_keeps_large_crew_photos_and_avoids_huge_originals()
    {
        static object Item(string id, int width, long size, string description = "ISS001-E-1 (1 May 2009) --- Earth observation of Fuji.")
        {
            var root = $"https://images-assets.nasa.gov/image/{id}/{id}";
            return new
            {
                data = new[] { new { nasa_id = id, title = "T", description } },
                links = new object[]
                {
                    new { rel = "canonical", href = root + "~orig.jpg", width, height = 2000, size },
                    new { rel = "alternate", href = root + "~large.jpg", width = 1920, height = 1280 },
                },
            };
        }

        var json = JsonSerializer.Serialize(new
        {
            collection = new { items = new[] { Item("iss1", 4000, 1000), Item("iss2", 4000, 90_000_000), Item("iss3", 1200, 10), Item("jsc4", 4000, 10), Item("iss5", 4000, 10, "Earth observation with a CubeSat deployed."),
                Item("iss6", 4000, 10, "Earth observation. Credit: ESA/Someone"), Item("iss7", 4000, 10, "Earth observation. Image courtesy of JAXA.") } },
        });

        var photos = await new NasaStationSource(Returns(_ => json)).GetPhotosAsync(new Settings(), TestContext.Current.CancellationToken);

        Assert.Equal(["iss1~orig.jpg", "iss2~large.jpg"], photos.Select(p => p.ImageUrl.Segments[^1]));
        Assert.Equal("Earth observation of Fuji.", photos[0].Description);
    }
}
