using System.Net;
using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

/// <summary>Calls the real services. An outage skips the test; a wrong answer fails it.</summary>
public class LiveSourceTests
{
    private const int Attempts = 3;

    // Skipped rather than passed when the services aren't being called.
    public static bool Enabled => Environment.GetEnvironmentVariable("LIVE_TESTS") == "1";

    [Theory(Skip = "Set LIVE_TESTS=1 to call the real services.", SkipUnless = nameof(Enabled))]
    [InlineData("bing")]
    [InlineData("commons")]
    [InlineData("nasa")]
    [InlineData("nps")]
    [InlineData("commons-daily")]
    [InlineData("nasa-station")]
    [InlineData("eso")]
    public async Task Returns_a_downloadable_photo(string id)
    {
        using var http = PhotoSources.CreateHttpClient();
        var source = PhotoSources.All(http, "unused").Single(s => s.Id == id);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var photos = await source.GetPhotosAsync(new Settings { NpsApiKey = "DEMO_KEY" });

                Assert.NotEmpty(photos);
                var photo = await source.CompleteAsync(photos[0]);
                Assert.NotEmpty(photo.Credit);
                using var response = await http.GetAsync(photo.ImageUrl, HttpCompletionOption.ResponseHeadersRead);
                if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    throw SourceException.Answered(source.Name, response.StatusCode);
                }

                Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} for {photo.ImageUrl}");
                Assert.StartsWith("image/", response.Content.Headers.ContentType?.MediaType);
                return;
            }
            catch (Exception e) when (e is SourceException { Temporary: true } or TaskCanceledException or HttpRequestException)
            {
                if (attempt == Attempts)
                {
                    Assert.Skip($"{source.Name} is unavailable: {e.Message}");
                }

                await Task.Delay(TimeSpan.FromSeconds(5 * attempt));
            }
        }
    }
}
