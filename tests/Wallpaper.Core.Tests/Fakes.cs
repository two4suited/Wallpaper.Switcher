using System.Net;
using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

internal sealed class FakeSetter : IWallpaperSetter
{
    public List<string> Applied { get; } = [];
    public bool Fail { get; set; }

    public Task SetAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        if (Fail)
        {
            throw new InvalidOperationException("Nope.");
        }

        Applied.Add(imagePath);
        return Task.CompletedTask;
    }
}

internal sealed class FakeSource(string id, bool daily, params string[] photos) : IPhotoSource
{
    public string Id => id;
    public string Name => id;
    public bool PublishesDaily => daily;
    public string[] Photos { get; set; } = photos;
    public int Fetches { get; private set; }

    public Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        Fetches++;
        return Task.FromResult<IReadOnlyList<Photo>>(
            [.. Photos.Select(p => new Photo(p, "Title " + p, "Someone", new Uri($"https://example.com/{p}.jpg")))]);
    }
}

internal sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public static HttpResponseMessage Image()
    {
        var content = new ByteArrayContent([1, 2, 3]);
        content.Headers.ContentType = new("image/jpeg");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}

internal sealed class FakeClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
