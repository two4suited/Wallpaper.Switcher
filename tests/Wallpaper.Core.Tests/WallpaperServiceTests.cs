using System.Net;
using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public sealed class WallpaperServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeHandler _handler = new();
    private readonly FakeSetter _setter = new();

    private WallpaperService Create() =>
        new(new HttpClient(_handler), _setter, _root, Path.Combine(_root, "favorites"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Refresh_applies_a_new_image_once()
    {
        var service = Create();

        await service.RefreshAsync();
        await service.RefreshAsync();

        Assert.Equal(["bing-20261226.jpg"], _setter.Applied);
    }

    [Fact]
    public async Task Refresh_keeps_the_users_choice_until_a_newer_image_appears()
    {
        var service = Create();
        await service.RefreshAsync();
        await service.NextAsync();

        await service.RefreshAsync();
        Assert.Equal("20261225", service.Current?.Date);

        _handler.Dates = ["20261227", "20261226", "20261225"];
        await service.RefreshAsync();
        Assert.Equal("20261227", service.Current?.Date);
    }

    [Fact]
    public async Task Next_wraps_back_to_the_newest()
    {
        var service = Create();
        await service.RefreshAsync();

        await service.NextAsync();
        await service.NextAsync();

        Assert.Equal("20261226", service.Current?.Date);
    }

    [Fact]
    public async Task Failed_apply_is_retried_on_the_next_refresh()
    {
        var service = Create();
        _setter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RefreshAsync());

        _setter.Fail = false;
        await service.RefreshAsync();

        Assert.Single(_setter.Applied);
    }

    [Fact]
    public async Task Uses_the_fallback_url_when_the_large_image_is_missing()
    {
        _handler.MissingLargeImage = true;

        await Create().RefreshAsync();

        Assert.Contains(_handler.Requests, r => r.EndsWith("_1920x1080.jpg", StringComparison.Ordinal));
        Assert.Single(_setter.Applied);
    }

    [Fact]
    public async Task A_stale_feed_does_not_change_the_wallpaper()
    {
        var service = Create();
        await service.RefreshAsync();

        _handler.Dates = ["20261225"];
        await service.RefreshAsync();

        Assert.Equal(["bing-20261226.jpg"], _setter.Applied);
    }

    [Fact]
    public async Task Saves_the_current_image_as_a_favorite()
    {
        var service = Create();
        Assert.Null(service.SaveFavorite());

        await service.RefreshAsync();

        Assert.True(File.Exists(service.SaveFavorite()));
    }

    private sealed class FakeSetter : IWallpaperSetter
    {
        public List<string> Applied { get; } = [];
        public bool Fail { get; set; }

        public Task SetAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new InvalidOperationException("Nope.");
            }

            Applied.Add(Path.GetFileName(imagePath));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public string[] Dates { get; set; } = ["20261226", "20261225"];
        public bool MissingLargeImage { get; set; }
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);

            HttpResponseMessage response =
                request.RequestUri == BingFeed.FeedUrl
                    ? new() { Content = new StringContent(Feed.Json([.. Dates.Select(Feed.Entry)])) }
                    : MissingLargeImage && url.EndsWith("_UHD.jpg", StringComparison.Ordinal)
                        ? new(HttpStatusCode.NotFound)
                        : new() { Content = Image() };
            return Task.FromResult(response);
        }

        private static ByteArrayContent Image()
        {
            var content = new ByteArrayContent([1, 2, 3]);
            content.Headers.ContentType = new("image/jpeg");
            return content;
        }
    }
}
