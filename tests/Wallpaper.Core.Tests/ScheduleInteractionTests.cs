using System.Net;
using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

/// <summary>How the change interval works with keeping, going back to and hiding pictures.</summary>
public sealed class ScheduleInteractionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeSetter _setter = new();
    private readonly FakeClock _clock = new();
    private readonly FakeSource _daily = new("daily", true, "20261226", "20261225");
    private readonly FakeSource _pool = new("pool", false, "a", "b", "c", "d", "e");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private WallpaperService Create(string source, int hours, Func<HttpRequestMessage, HttpResponseMessage>? respond = null)
    {
        var service = new WallpaperService(new HttpClient(new FakeHandler(respond ?? (_ => FakeHandler.Image()))), _setter,
            [_daily, _pool], _root, Path.Combine(_root, "favorites"), _clock);
        new Settings { Source = source, ChangeHours = hours }.Save(service.SettingsPath);
        return service;
    }

    private async Task<bool> ChangesAfter(WallpaperService service, TimeSpan wait)
    {
        var before = _setter.Applied.Count;
        _clock.Now += wait;
        await service.RefreshAsync();
        return _setter.Applied.Count > before;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(24)]
    [InlineData(168)]
    public async Task A_kept_picture_stays_whatever_the_interval(int hours)
    {
        var service = Create("daily,pool", hours);
        await service.RefreshAsync();
        await service.SetKeepPictureAsync(true);

        Assert.False(await ChangesAfter(service, TimeSpan.FromDays(30)));
    }

    [Fact]
    public async Task A_keep_ticked_during_a_download_stops_an_hourly_change()
    {
        var service = Create("pool", 1);
        await service.RefreshAsync();
        var before = service.State;

        var held = new TaskCompletionSource();
        _pool.Hold = held.Task;
        var changing = ChangesAfter(service, TimeSpan.FromHours(1));
        var keeping = service.SetKeepPictureAsync(true);
        held.SetResult();

        Assert.False(await changing);
        await keeping;
        Assert.Equal(before.PhotoId, service.State.PhotoId);
        Assert.Equal(before.ChangedAt, service.State.ChangedAt);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(168)]
    public async Task A_picture_gone_back_to_stays_for_the_interval(int hours)
    {
        var service = Create("pool", hours);
        await service.RefreshAsync();
        var first = service.State.PhotoId;
        await service.NextAsync();
        _clock.Now += TimeSpan.FromMinutes(20);
        await service.PreviousAsync();

        Assert.Equal(_clock.Now, service.State.ChangedAt);
        var almost = hours > 24 ? TimeSpan.FromDays(6) : TimeSpan.FromHours(hours) - TimeSpan.FromMinutes(30);
        Assert.False(await ChangesAfter(service, almost));
        Assert.Equal(first, service.State.PhotoId);
        // A week counts calendar days, so a little more than the rest of it.
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(13)));
    }

    [Fact]
    public async Task A_picture_gone_back_to_stays_for_the_rest_of_the_day_at_daily()
    {
        var service = Create("daily", 24);
        await service.RefreshAsync();
        await service.NextAsync();
        await service.PreviousAsync();
        _daily.Photos = ["20261227", "20261226"];

        Assert.False(await ChangesAfter(service, TimeSpan.FromHours(11)));
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task Going_back_and_hiding_remember_which_daily_sources_had_a_turn()
    {
        var service = Create("daily,pool", 1);
        await service.RefreshAsync();
        var shownOn = service.State.DailyShownOn["daily"];
        await service.NextAsync();

        await service.PreviousAsync();
        Assert.Equal(shownOn, service.State.DailyShownOn["daily"]);

        await service.HideAsync();
        Assert.Equal(shownOn, service.State.DailyShownOn["daily"]);
        Assert.Equal(_clock.Now, service.State.ChangedAt);
    }

    [Theory]
    [InlineData("pool", 168)]
    [InlineData("daily", 168)]
    [InlineData("daily,pool", 168)]
    [InlineData("daily,pool", 1)]
    [InlineData("daily", 1)]
    public async Task A_hidden_picture_still_up_is_replaced_at_the_next_check(string sources, int hours)
    {
        var service = Create(sources, hours);
        await service.RefreshAsync();
        var hidden = service.State.PhotoId;

        _daily.Error = _pool.Error = new SourceException("Down.");
        await Assert.ThrowsAsync<SourceException>(() => service.HideAsync());
        _daily.Error = _pool.Error = null;

        Assert.True(await ChangesAfter(service, TimeSpan.Zero));
        Assert.NotEqual(hidden, service.State.PhotoId);
    }

    [Fact]
    public async Task A_daily_source_whose_newest_is_hidden_passes_its_turn()
    {
        var service = Create("daily,pool", 1);
        File.WriteAllText(Path.Combine(_root, "hidden.json"), """["daily:20261227"]""");
        await service.RefreshAsync();
        _daily.Photos = ["20261227", "20261224"];

        for (var hour = 0; hour < 3; hour++)
        {
            Assert.True(await ChangesAfter(service, TimeSpan.FromDays(hour == 0 ? 1 : 0) + TimeSpan.FromHours(1)));
            Assert.Equal("pool", service.State.SourceId);
        }
    }

    [Fact]
    public async Task A_picture_shown_because_the_newest_failed_to_download_does_not_use_up_the_turn()
    {
        var broken = true;
        var service = Create("daily,pool", 1, r => broken && r.RequestUri!.AbsolutePath == "/20261226.jpg"
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : FakeHandler.Image());
        await service.RefreshAsync();
        Assert.Equal("20261225", service.State.PhotoId);
        Assert.Empty(service.State.DailyShownOn);

        broken = false;
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.Equal("20261226", service.State.PhotoId);
    }

    [Fact]
    public async Task An_unsuitable_newest_picture_passes_its_turn_without_using_it()
    {
        var service = Create("daily,pool", 1, r =>
        {
            if (r.RequestUri!.AbsolutePath != "/20261227.jpg")
            {
                return FakeHandler.Image();
            }

            var content = new ByteArrayContent([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 10, 0, 0, 0, 10]);
            content.Headers.ContentType = new("image/png");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        await service.RefreshAsync();
        var shownOn = service.State.DailyShownOn["daily"];
        _daily.Photos = ["20261227", "20261226", "20261225"];

        _clock.Now += TimeSpan.FromDays(1);
        for (var hour = 0; hour < 3; hour++)
        {
            Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
            Assert.Equal("pool", service.State.SourceId);
        }

        Assert.Equal(shownOn, service.State.DailyShownOn["daily"]);
    }

    [Fact]
    public async Task A_second_keep_click_during_a_change_undoes_the_first()
    {
        var service = Create("pool", 1);
        await service.RefreshAsync();

        var held = new TaskCompletionSource();
        _pool.Hold = held.Task;
        var changing = ChangesAfter(service, TimeSpan.FromHours(1));

        var first = service.SetKeepPictureAsync(!service.KeepPicture);
        Assert.True(service.KeepPicture);
        var second = service.SetKeepPictureAsync(!service.KeepPicture);
        Assert.False(service.KeepPicture);
        held.SetResult();

        Assert.True(await changing);
        await Task.WhenAll(first, second);
        Assert.False(service.KeepPicture);
        Assert.False(Settings.Load(service.SettingsPath).KeepPicture);
    }

    [Fact]
    public async Task Once_saved_the_keep_choice_follows_the_settings()
    {
        var service = Create("pool", 1);
        await service.SetKeepPictureAsync(true);

        await service.UpdateSettingsAsync(s => s with { KeepPicture = false });

        Assert.False(service.KeepPicture);
    }

    [Fact]
    public async Task A_keep_that_cannot_be_saved_is_forgotten()
    {
        var service = Create("pool", 1);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.SetKeepPictureAsync(true, new CancellationToken(canceled: true)));

        Assert.False(service.KeepPicture);
    }

    // Each daily source named has had its turn today, and the picture on screen is from a source not ticked.
    private async Task<WallpaperService> WithDroppedPictureUp(string selected)
    {
        var second = new FakeSource("daily2", true, "20261226", "20261225");
        var service = new WallpaperService(new HttpClient(new FakeHandler(_ => FakeHandler.Image())), _setter,
            [_daily, _pool, second, new FakeSource("other", false, "x")], _root, Path.Combine(_root, "favorites"), _clock);
        foreach (var source in new[] { "daily", "daily2", "other" })
        {
            new Settings { Source = source, ChangeHours = 1 }.Save(service.SettingsPath);
            await service.RefreshAsync();
        }

        new Settings { Source = selected, ChangeHours = 1 }.Save(service.SettingsPath);
        return service;
    }

    [Fact]
    public async Task A_dropped_picture_is_not_replaced_by_a_daily_source_that_had_its_turn()
    {
        var service = await WithDroppedPictureUp("daily,pool");

        await service.RefreshAsync();

        Assert.Equal("pool", service.State.SourceId);
    }

    [Fact]
    public async Task A_daily_source_gets_a_second_turn_when_the_others_cannot_replace_the_picture()
    {
        var service = await WithDroppedPictureUp("daily,pool");
        _pool.Error = new SourceException("Down.");

        await service.RefreshAsync();

        Assert.Equal("daily", service.State.SourceId);
    }

    [Fact]
    public async Task Only_daily_sources_still_replace_a_dropped_picture()
    {
        var service = await WithDroppedPictureUp("daily,daily2");

        await service.RefreshAsync();

        Assert.Equal("daily", service.State.SourceId);
    }

    [Fact]
    public async Task A_daily_source_that_cannot_be_listed_is_asked_once()
    {
        var service = await WithDroppedPictureUp("daily,pool");
        _daily.Error = _pool.Error = new SourceException("Down.");
        _clock.Now += TimeSpan.FromDays(1);
        var before = _daily.Fetches;

        await Assert.ThrowsAsync<SourceException>(() => service.RefreshAsync());

        Assert.Equal(before + 1, _daily.Fetches);
    }

    [Fact]
    public async Task A_hidden_picture_is_not_replaced_by_a_daily_source_that_had_its_turn()
    {
        var service = Create("daily,pool", 1);
        await service.RefreshAsync();
        await ChangesAfter(service, TimeSpan.FromHours(1));
        var hidden = service.State.PhotoId;
        File.WriteAllText(Path.Combine(_root, "hidden.json"), $"""["pool:{hidden}"]""");

        await service.RefreshAsync();

        Assert.Equal("pool", service.State.SourceId);
        Assert.NotEqual(hidden, service.State.PhotoId);
    }

    [Fact]
    public async Task A_hidden_picture_is_not_recorded_as_a_change_when_nothing_suits()
    {
        var service = Create("daily,pool", 1, r =>
        {
            if (r.RequestUri!.AbsolutePath != "/20261227.jpg")
            {
                return FakeHandler.Image();
            }

            var content = new ByteArrayContent([1, 2, 3]);
            content.Headers.ContentType = new("image/jpeg");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        _daily.Photos = ["20261226"];
        await service.RefreshAsync();
        var changedAt = service.State.ChangedAt;
        File.WriteAllText(Path.Combine(_root, "hidden.json"), """["daily:20261226"]""");
        _daily.Photos = ["20261227", "20261226"];
        _pool.Error = new SourceException("Down.");
        _clock.Now += TimeSpan.FromDays(1);

        await Assert.ThrowsAsync<SourceException>(() => service.RefreshAsync());

        Assert.Equal(changedAt, service.State.ChangedAt);
    }

    [Fact]
    public async Task Hiding_does_not_give_a_daily_source_a_second_turn()
    {
        var service = Create("daily,pool", 1);
        await service.RefreshAsync();
        await ChangesAfter(service, TimeSpan.FromHours(1));
        var hidden = service.State.PhotoId;

        await service.HideAsync();

        Assert.Equal("pool", service.State.SourceId);
        Assert.NotEqual(hidden, service.State.PhotoId);
    }
}
