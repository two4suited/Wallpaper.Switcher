using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

/// <summary>Calls the real services. Only does anything when LIVE_TESTS is set.</summary>
public class LiveSourceTests
{
    [Theory]
    [InlineData("bing")]
    [InlineData("commons")]
    [InlineData("nasa")]
    [InlineData("nps")]
    public async Task Returns_a_downloadable_photo(string id)
    {
        if (Environment.GetEnvironmentVariable("LIVE_TESTS") != "1")
        {
            return;
        }

        using var http = PhotoSources.CreateHttpClient();
        var source = PhotoSources.All(http, "unused").Single(s => s.Id == id);

        var photos = await source.GetPhotosAsync(new Settings { NpsApiKey = "DEMO_KEY" });

        Assert.NotEmpty(photos);
        using var response = await http.GetAsync(photos[0].ImageUrl, HttpCompletionOption.ResponseHeadersRead);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} for {photos[0].ImageUrl}");
        Assert.StartsWith("image/", response.Content.Headers.ContentType?.MediaType);
    }
}
