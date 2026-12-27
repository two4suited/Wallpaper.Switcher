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
    public async Task Nasa_skips_videos_and_copyrighted_pictures()
    {
        var json = """
            [{"date":"2026-12-01","title":"Free","media_type":"image","url":"https://apod.nasa.gov/apod/image/a.jpg"},
             {"date":"2026-12-02","media_type":"image","copyright":"Someone","url":"https://apod.nasa.gov/apod/image/b.jpg"},
             {"date":"2026-12-03","media_type":"video","url":"https://apod.nasa.gov/apod/image/c.jpg"}]
            """;

        var photo = Assert.Single(await new NasaSource(Returns(json)).GetPhotosAsync(new Settings()));

        Assert.Equal("Free", photo.Title);
    }

    [Fact]
    public async Task Folder_lists_pictures()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "a.JPG"), [1]);
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "x");

            var photo = Assert.Single(await new FolderSource(folder).GetPhotosAsync(new Settings()));

            Assert.True(photo.ImageUrl.IsFile);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
