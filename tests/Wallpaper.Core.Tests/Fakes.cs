using System.Net;
using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

internal sealed class FakeSetter : IWallpaperSetter
{
    public List<string> Applied { get; } = [];
    public bool Fail { get; set; }
    public bool Filled { get; private set; }

    /// <summary>Holds each change until it completes.</summary>
    public Task Hold { get; set; } = Task.CompletedTask;

    public int Displays { get; set; } = 1;

    /// <summary>What each display shows.</summary>
    public string[] Screens { get; private set; } = [];

    public int Counts { get; private set; }

    public bool FailCount { get; set; }

    public Task<int> CountDisplaysAsync(CancellationToken cancellationToken = default)
    {
        if (FailCount)
        {
            throw new InvalidOperationException("No count.");
        }

        Counts++;
        return Task.FromResult(Displays);
    }

    public async Task SetEachAsync(IReadOnlyList<string> imagePaths, bool fill, CancellationToken cancellationToken = default)
    {
        await SetAsync(imagePaths[0], fill, cancellationToken);
        Screens = [.. Enumerable.Range(0, Displays).Select(i => imagePaths[i % imagePaths.Count])];
    }

    public async Task SetAsync(string imagePath, bool fill, CancellationToken cancellationToken = default)
    {
        await Hold;
        if (Fail)
        {
            throw new InvalidOperationException("Nope.");
        }

        Applied.Add(imagePath);
        Screens = [.. Enumerable.Repeat(imagePath, Displays)];
        Filled = fill;
    }
}

internal sealed class FakeSource(string id, bool daily, params string[] photos) : IPhotoSource
{
    public string Id => id;
    public string Name => id;
    public bool PublishesDaily => daily;
    public string[] Photos { get; set; } = photos;
    public int Fetches { get; private set; }
    public Exception? Error { get; set; }

    /// <summary>Holds each fetch until it completes.</summary>
    public Task Hold { get; set; } = Task.CompletedTask;

    public async Task<IReadOnlyList<Photo>> GetPhotosAsync(Settings settings, CancellationToken cancellationToken = default)
    {
        Fetches++;
        if (Error is not null)
        {
            throw Error;
        }

        await Hold;
        return [.. Photos.Select(p => new Photo(p, "Title " + p, "Someone", new Uri($"https://example.com/{p}.jpg")))];
    }
}

internal sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public static HttpResponseMessage Image()
    {
        // The start of a 3840x2160 PNG: enough for its size to be read.
        var content = new ByteArrayContent([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 15, 0, 0, 0, 8, 112]);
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
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;
    public override TimeZoneInfo LocalTimeZone => Zone;
}
