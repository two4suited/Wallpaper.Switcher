using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public class BingFeedTests
{
    [Fact]
    public void Parses_an_entry()
    {
        var image = Assert.Single(BingFeed.Parse(Feed.Json(Feed.Entry("20261226"))));

        Assert.Equal("20261226", image.Date);
        Assert.Equal("Title 20261226", image.Title);
        Assert.Equal("https://www.bing.com/th?id=OHR.20261226_UHD.jpg", image.ImageUrl.AbsoluteUri);
        Assert.Equal("https://example.com/info", image.InfoUrl?.AbsoluteUri);
    }

    [Theory]
    [InlineData("../../ab", "/th?id=x")]
    [InlineData("20261226", "//example.com/x")]
    [InlineData("20261226", "https://example.com/x")]
    public void Skips_unsafe_entries(string date, string path)
    {
        var json = $$"""{"images":[{"startdate":"{{date}}","urlbase":"{{path}}","url":"{{path}}"}]}""";

        Assert.Empty(BingFeed.Parse(json));
    }

    [Fact]
    public void Ignores_an_info_link_that_is_not_https()
    {
        var json = """{"images":[{"startdate":"20261226","urlbase":"/a","url":"/a.jpg","copyrightlink":"file:///tmp/x"}]}""";

        Assert.Null(Assert.Single(BingFeed.Parse(json)).InfoUrl);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    public void Rejects_a_feed_without_images(string json) =>
        Assert.Throws<FormatException>(() => BingFeed.Parse(json));
}
