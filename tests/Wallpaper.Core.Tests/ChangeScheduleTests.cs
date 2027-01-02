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

    private WallpaperService Create(string source, int hours)
    {
        var service = new WallpaperService(new HttpClient(new FakeHandler(_ => FakeHandler.Image())), _setter,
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
