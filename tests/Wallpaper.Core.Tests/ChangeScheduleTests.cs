using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public sealed class ChangeScheduleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeSetter _setter = new();
    private readonly FakeClock _clock = new();
    private readonly FakeSource _daily = new("daily", true, "20261226", "20261225");
    private readonly FakeSource _pool = new("pool", false, "a", "b", "c", "d", "e");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private WallpaperService Create(string source, int hours, Func<HttpRequestMessage, HttpResponseMessage>? respond = null,
        params IPhotoSource[] more)
    {
        var service = new WallpaperService(new HttpClient(new FakeHandler(respond ?? (_ => FakeHandler.Image()))), _setter,
            [_daily, _pool, .. more], _root, Path.Combine(_root, "favorites"), _clock);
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
    public async Task A_short_interval_changes_when_it_has_passed(int hours)
    {
        var service = Create("pool", hours);
        await service.RefreshAsync();

        Assert.False(await ChangesAfter(service, TimeSpan.FromHours(hours) - TimeSpan.FromMinutes(30)));
        Assert.Equal(1, _pool.Fetches);
        // A check a few seconds short of the interval still counts.
        Assert.True(await ChangesAfter(service, TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task A_week_is_seven_calendar_days()
    {
        var service = Create("pool", 168);
        await service.RefreshAsync();

        Assert.False(await ChangesAfter(service, TimeSpan.FromDays(6)));
        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(1)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(24)]
    [InlineData(168)]
    public async Task A_change_missed_while_asleep_happens_at_the_next_check(int hours)
    {
        var service = Create("pool", hours);
        await service.RefreshAsync();

        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(30)));
        Assert.Equal(2, _setter.Applied.Count);
    }

    [Fact]
    public async Task A_clock_set_back_does_not_stall_changes()
    {
        var service = Create("pool", 1);
        await service.RefreshAsync();

        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(-2)));
    }

    [Fact]
    public async Task A_lone_daily_source_changes_no_more_often_than_it_publishes()
    {
        var service = Create("daily", 1);
        await service.RefreshAsync();

        Assert.False(await ChangesAfter(service, TimeSpan.FromHours(5)));

        _daily.Photos = ["20261227", "20261226"];
        Assert.True(await ChangesAfter(service, TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public async Task A_lone_daily_source_is_not_asked_before_a_week_is_up()
    {
        var service = Create("daily", 168);
        await service.RefreshAsync();
        _daily.Photos = ["20261227", "20261226"];

        Assert.False(await ChangesAfter(service, TimeSpan.FromDays(1)));
        Assert.Equal(1, _daily.Fetches);
        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(6)));
    }

    [Fact]
    public async Task At_a_short_interval_a_daily_source_gets_one_turn_a_day()
    {
        var service = Create("daily,pool", 1);
        await service.RefreshAsync();
        Assert.Equal("daily", service.State.SourceId);

        for (var hour = 0; hour < 3; hour++)
        {
            Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
            Assert.Equal("pool", service.State.SourceId);
        }

        Assert.Equal(1, _daily.Fetches);

        _daily.Photos = ["20261227", "20261226"];
        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(1)));
        Assert.Equal("20261227", service.State.PhotoId);
    }

    [Fact]
    public async Task A_daily_source_with_nothing_new_passes_its_turn()
    {
        _daily.Photos = ["20261226"];
        var service = Create("daily,pool", 1);
        await service.RefreshAsync();

        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(1)));
        Assert.Equal("pool", service.State.SourceId);
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.Equal("pool", service.State.SourceId);

        _daily.Photos = ["20261227", "20261226"];
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.Equal("20261227", service.State.PhotoId);
    }

    [Fact]
    public async Task Old_daily_pictures_do_not_take_turns_once_the_history_is_full()
    {
        var first = new DateOnly(2026, 12, 26);
        string[] Feed(DateOnly newest) => [.. Enumerable.Range(0, 14).Select(i => newest.AddDays(-i).ToString("yyyyMMdd"))];
        _daily.Photos = Feed(first);
        _pool.Photos = [.. Enumerable.Range(0, 30).Select(i => "p" + i)];
        var service = Create("daily,pool", 1);
        await service.RefreshAsync();

        var shown = new List<string>();
        for (var hour = 0; hour < 300; hour++)
        {
            var today = DateOnly.FromDateTime((_clock.Now + TimeSpan.FromHours(1)).UtcDateTime);
            _daily.Photos = Feed(today);
            Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
            if (service.State.SourceId == "daily")
            {
                Assert.Equal(today.ToString("yyyyMMdd"), service.State.PhotoId);
                shown.Add(service.State.PhotoId!);
            }
        }

        Assert.Equal(shown.Distinct(), shown);
        Assert.Equal(13, shown.Count);
    }

    [Fact]
    public async Task A_turn_before_publication_does_not_use_up_the_day()
    {
        var service = Create("daily,pool", 1);
        await service.RefreshAsync();

        // The next morning, before the new picture is out.
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(13)));
        Assert.Equal("pool", service.State.SourceId);
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.Equal("pool", service.State.SourceId);

        _daily.Photos = ["20261227", "20261226"];
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.Equal("20261227", service.State.PhotoId);
    }

    [Fact]
    public async Task A_repeat_does_not_use_up_a_daily_sources_turn()
    {
        _daily.Photos = ["20261226"];
        var service = Create("daily", 24);
        await service.RefreshAsync();
        _clock.Now += TimeSpan.FromDays(1);
        await service.NextAsync();

        Assert.Equal(new DateOnly(2026, 12, 26), service.State.DailyShownOn["daily"]);
    }

    [Fact]
    public async Task Only_daily_sources_at_a_short_interval_wait_for_new_pictures()
    {
        var other = new FakeSource("other", true, "20261226");
        _daily.Photos = ["20261226"];
        var service = Create("daily,other", 1, null, other);
        await service.RefreshAsync();
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.Equal("other", service.State.SourceId);

        Assert.False(await ChangesAfter(service, TimeSpan.FromHours(1)));
        Assert.False(await ChangesAfter(service, TimeSpan.FromDays(1)));

        _daily.Photos = ["20261227", "20261226"];
        Assert.True(await ChangesAfter(service, TimeSpan.FromMinutes(30)));
        Assert.Equal("20261227", service.State.PhotoId);
    }

    [Fact]
    public async Task A_week_is_not_lost_when_nothing_suits_the_screen()
    {
        _daily.Photos = ["1"];
        var service = Create("daily", 168, r => r.RequestUri!.AbsolutePath == "/2.jpg"
            ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = Tiny() }
            : FakeHandler.Image());
        await service.RefreshAsync();

        _daily.Photos = ["2", "1"];
        Assert.False(await ChangesAfter(service, TimeSpan.FromDays(7)));

        _daily.Photos = ["3", "2", "1"];
        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(1)));
        Assert.Equal("3", service.State.PhotoId);
    }

    private static ByteArrayContent Tiny()
    {
        var content = new ByteArrayContent([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 10, 0, 0, 0, 10]);
        content.Headers.ContentType = new("image/png");
        return content;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(24, true)]
    [InlineData(48, false)]
    [InlineData(168, false)]
    public void One_day_back_is_travel_over_long_intervals(int hours, bool due)
    {
        var now = _clock.Now;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var state = new AppState { ChangedOn = today.AddDays(1), ChangedAt = now - TimeSpan.FromMinutes(1) };

        // Below a day only the time of the change counts.
        Assert.Equal(due, new ChangeSchedule(hours).IsDue(state, now, today));
        Assert.True(new ChangeSchedule(hours).IsDue(state with { ChangedOn = today.AddDays(2), ChangedAt = now.AddDays(2) }, now, today));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(48)]
    public async Task Intervals_over_a_day_round_up_to_whole_days(int hours)
    {
        var service = Create("pool", hours);
        await service.RefreshAsync();

        Assert.False(await ChangesAfter(service, TimeSpan.FromDays(1)));
        Assert.True(await ChangesAfter(service, TimeSpan.FromDays(1)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(24, false)]
    public async Task A_state_file_from_before_still_works(int hours, bool changes)
    {
        var service = Create("pool", hours);
        File.WriteAllText(Path.Combine(_root, "state.json"),
            """{"SourceId":"pool","PhotoId":"a","FileName":"x.jpg","ChangedOn":"2026-12-26","History":["pool:a"]}""");

        Assert.Empty(service.State.DailyShownOn);
        Assert.Equal(changes, await ChangesAfter(service, TimeSpan.Zero));
    }

    // Spring forward and fall back in New York: an hour is an hour, whatever the wall clock says.
    [Theory]
    [InlineData("2027-03-14T06:30:00Z")]
    [InlineData("2027-11-07T05:30:00Z")]
    public async Task Hourly_counts_real_time_across_a_clock_change(string start)
    {
        _clock.Zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        _clock.Now = DateTimeOffset.Parse(start, System.Globalization.CultureInfo.InvariantCulture);
        var service = Create("pool", 1);
        await service.RefreshAsync();

        Assert.False(await ChangesAfter(service, TimeSpan.FromMinutes(30)));
        Assert.True(await ChangesAfter(service, TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public async Task Daily_turns_over_at_local_midnight()
    {
        _clock.Zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        // 23:30 the evening before the clocks go forward.
        _clock.Now = new(2027, 3, 14, 4, 30, 0, TimeSpan.Zero);
        var service = Create("pool", 24);
        await service.RefreshAsync();

        Assert.True(await ChangesAfter(service, TimeSpan.FromMinutes(30)));
        Assert.Equal(new DateOnly(2027, 3, 14), service.State.ChangedOn);
        Assert.False(await ChangesAfter(service, TimeSpan.FromHours(22)));
    }

    [Fact]
    public async Task Daily_is_the_default_and_replaces_nonsense()
    {
        Assert.Equal(24, new Settings().ChangeHours);

        var service = Create("pool", -1);
        await service.RefreshAsync();

        Assert.False(await ChangesAfter(service, TimeSpan.FromHours(11)));
        Assert.True(await ChangesAfter(service, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Merging_takes_the_interval_only_if_it_was_changed()
    {
        var shown = new Settings();

        Assert.Equal(1, SettingsForm.Merge(shown, shown, shown with { ChangeHours = 1 }).ChangeHours);
        Assert.Equal(168, SettingsForm.Merge(shown with { ChangeHours = 168 }, shown, shown).ChangeHours);
    }
}
