using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public sealed class PerDisplayTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeSetter _setter = new() { Displays = 2 };
    private readonly FakeClock _clock = new();
    private readonly FakeSource _daily = new("daily", true, "20261226", "20261225", "20261224", "20261223");
    private readonly FakeSource _pool = new("pool", false, "a", "b", "c", "d", "e", "f");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private WallpaperService Create(string source = "pool", bool perDisplay = true, int hours = 24)
    {
        var service = new WallpaperService(new HttpClient(new FakeHandler(_ => FakeHandler.Image())), _setter,
            [_daily, _pool], _root, Path.Combine(_root, "favorites"), _clock);
        new Settings { Source = source, PicturePerDisplay = perDisplay, ChangeHours = hours }.Save(service.SettingsPath);
        return service;
    }

    private static string[] Ids(WallpaperService service) => [.. service.OnScreen.Select(p => p.PhotoId)];

    private string[] Files(WallpaperService service) =>
        [.. service.OnScreen.Select(p => Path.Combine(_root, "images", p.FileName))];

    [Fact]
    public async Task Off_by_default_shows_one_picture_without_asking_about_displays()
    {
        var service = Create(perDisplay: false);
        await service.RefreshAsync();

        Assert.False(new Settings().PicturePerDisplay);
        Assert.Single(service.OnScreen);
        Assert.Empty(service.State.More);
        Assert.Single(_setter.Screens.Distinct());
        Assert.Equal(0, _setter.Counts);
    }

    [Fact]
    public async Task Each_display_gets_its_own_picture_from_one_request()
    {
        _setter.Displays = 3;
        var service = Create();

        await service.RefreshAsync();

        Assert.Equal(3, Ids(service).Distinct().Count());
        Assert.Equal(Files(service), _setter.Screens);
        Assert.Equal(1, _pool.Fetches);
        Assert.Equal(3, service.State.History.Count);
    }

    [Fact]
    public async Task Hiding_one_of_several_does_not_give_a_daily_source_a_second_turn()
    {
        var service = Create("daily,pool", hours: 1);
        await service.RefreshAsync();

        await service.HideAsync();

        Assert.Equal(["pool", "daily"], service.OnScreen.Select(p => p.SourceId));
    }

    [Fact]
    public async Task A_daily_source_replaces_a_hidden_picture_when_no_other_can()
    {
        var service = Create("daily,pool", hours: 1);
        await service.RefreshAsync();
        _pool.Error = new SourceException("Down.");

        await service.HideAsync();

        Assert.Equal(["20261224", "20261225"], Ids(service));
    }

    [Fact]
    public async Task A_display_left_empty_by_a_hide_is_filled_within_the_limit_later()
    {
        var service = Create("daily,pool", hours: 1);
        await service.RefreshAsync();
        _daily.Error = _pool.Error = new SourceException("Down.");
        await service.HideAsync();
        Assert.Single(service.OnScreen);
        _daily.Error = _pool.Error = null;

        await service.RefreshAsync();

        Assert.Equal(["daily", "pool"], service.OnScreen.Select(p => p.SourceId).Order());
    }

    [Fact]
    public async Task Going_back_fills_a_new_display_within_the_limit()
    {
        _setter.Displays = 1;
        var service = Create("daily,pool", hours: 1);
        await service.RefreshAsync();
        await service.NextAsync();
        _setter.Displays = 2;

        await service.PreviousAsync();

        Assert.Equal(["daily", "pool"], service.OnScreen.Select(p => p.SourceId));
    }

    [Fact]
    public async Task A_daily_source_fills_the_other_displays_with_earlier_days()
    {
        var service = Create("daily");

        await service.RefreshAsync();
        Assert.Equal(["20261226", "20261225"], Ids(service));

        await service.RefreshAsync();
        Assert.Single(_setter.Applied);

        await service.NextAsync();
        Assert.Equal(["20261224", "20261223"], Ids(service));

        _clock.Now = _clock.Now.AddDays(1);
        _daily.Photos = ["20261227", .. _daily.Photos];
        await service.RefreshAsync();
        Assert.Equal("20261227", Ids(service)[0]);
        Assert.Equal(2, Ids(service).Distinct().Count());
    }

    [Fact]
    public async Task Between_daily_turns_only_the_newest_is_taken_and_others_fill_in()
    {
        var service = Create("daily,pool", hours: 1);

        await service.RefreshAsync();
        _clock.Now = _clock.Now.AddHours(1);
        await service.RefreshAsync();
        Assert.All(service.OnScreen, p => Assert.Equal("pool", p.SourceId));

        _daily.Photos = ["20261227", .. _daily.Photos];
        _clock.Now = _clock.Now.AddDays(1);
        await service.RefreshAsync();

        // The daily source gives its newest only; the next source fills the other display.
        Assert.Equal("20261227", Ids(service)[0]);
        Assert.Equal("pool", service.OnScreen[1].SourceId);
        Assert.Equal(_clock.Now.Date, service.State.DailyShownOn["daily"].ToDateTime(default));

        for (var hour = 0; hour < 3; hour++)
        {
            _clock.Now = _clock.Now.AddHours(1);
            await service.RefreshAsync();
            Assert.All(service.OnScreen, p => Assert.Equal("pool", p.SourceId));
        }
    }

    [Fact]
    public async Task With_too_few_pictures_they_repeat_and_the_source_is_not_asked_again_on_every_reapply()
    {
        _pool.Photos = ["a"];
        var service = Create();

        await service.RefreshAsync();
        Assert.Single(service.OnScreen);
        Assert.Equal(2, _setter.Screens.Length);
        await service.ReapplyAsync();
        var fetches = _pool.Fetches;
        await service.ReapplyAsync();
        await service.ReapplyAsync();

        Assert.Equal(fetches, _pool.Fetches);
    }

    [Fact]
    public async Task A_new_display_gets_a_picture_and_the_others_keep_theirs()
    {
        var service = Create();
        await service.RefreshAsync();
        service.SetKeepPicture(true);
        var before = Ids(service);
        var changedAt = service.State.ChangedAt;
        _clock.Now = _clock.Now.AddHours(1);

        _setter.Displays = 3;
        await service.ReapplyAsync();

        Assert.Equal(before, Ids(service).Take(2));
        Assert.Equal(3, Ids(service).Distinct().Count());
        Assert.Equal(changedAt, service.State.ChangedAt);
        Assert.Equal(Files(service), _setter.Screens);
    }

    [Fact]
    public async Task A_display_that_comes_back_gets_its_picture_again()
    {
        var service = Create();
        await service.RefreshAsync();
        var both = Ids(service);

        _setter.Displays = 1;
        await service.ReapplyAsync();
        Assert.Equal(both.Take(1), Ids(service));

        _setter.Displays = 2;
        await service.ReapplyAsync();
        Assert.Equal(both, Ids(service));
        Assert.Equal(1, _pool.Fetches);
    }

    [Fact]
    public async Task Turning_the_option_on_and_off_takes_effect_at_once()
    {
        var service = Create(perDisplay: false);
        await service.RefreshAsync();
        var first = service.State.PhotoId;

        await service.UpdateSettingsAsync(s => s with { PicturePerDisplay = true });
        await service.ReapplyAsync();
        Assert.Equal(first, Ids(service)[0]);
        Assert.Equal(2, _setter.Screens.Distinct().Count());

        await service.UpdateSettingsAsync(s => s with { PicturePerDisplay = false });
        await service.ReapplyAsync();
        Assert.Equal([first!], Ids(service));
        Assert.Empty(service.State.More);
        Assert.Single(_setter.Screens.Distinct());
    }

    [Fact]
    public async Task Previous_restores_the_previous_set()
    {
        var service = Create();
        await service.RefreshAsync();
        var first = Ids(service);
        var screens = _setter.Screens;
        await service.NextAsync();
        Assert.True(service.CanGoBack);

        await service.PreviousAsync();

        Assert.Equal(first, Ids(service));
        Assert.Equal(screens, _setter.Screens);
        Assert.False(service.CanGoBack);
    }

    [Fact]
    public async Task Hiding_one_picture_replaces_it_and_leaves_the_others()
    {
        var service = Create();
        await service.RefreshAsync();
        await service.NextAsync();
        var shown = service.OnScreen;

        await service.HideAsync(shown[1]);

        Assert.Equal(shown[0].PhotoId, Ids(service)[0]);
        Assert.NotEqual(shown[1].PhotoId, Ids(service)[1]);
        Assert.Equal(Files(service), _setter.Screens);

        await service.PreviousAsync();
        Assert.DoesNotContain(shown[1].PhotoId, Ids(service));
        for (var i = 0; i < 8; i++)
        {
            await service.NextAsync();
            Assert.DoesNotContain(shown[1].PhotoId, Ids(service));
        }
    }

    [Fact]
    public async Task Hiding_the_first_picture_puts_the_replacement_in_its_place()
    {
        var service = Create();
        await service.RefreshAsync();
        var shown = service.OnScreen;

        await service.HideAsync();

        Assert.Equal(shown[1].PhotoId, Ids(service)[1]);
        Assert.NotEqual(shown[0].PhotoId, service.State.PhotoId);
    }

    [Fact]
    public async Task A_hidden_picture_leaves_the_screen_even_with_the_source_down()
    {
        var service = Create();
        await service.RefreshAsync();
        var shown = service.OnScreen;
        _pool.Error = new SourceException("Down.");

        await service.HideAsync(shown[1]);

        Assert.Equal([shown[0].PhotoId], Ids(service));
        Assert.Single(_setter.Screens.Distinct());

        _pool.Error = null;
        await service.RefreshAsync();
        Assert.Equal(2, Ids(service).Length);
        Assert.DoesNotContain(shown[1].PhotoId, Ids(service));
    }

    [Fact]
    public async Task A_screen_that_could_not_be_set_after_hiding_is_set_by_the_next_refresh()
    {
        var service = Create();
        await service.RefreshAsync();
        _setter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.HideAsync(service.OnScreen[1]));

        _setter.Fail = false;
        await service.RefreshAsync();

        Assert.Equal(Files(service), _setter.Screens);
    }

    [Fact]
    public async Task Keep_keeps_every_picture()
    {
        var service = Create(hours: 1);
        await service.RefreshAsync();
        service.SetKeepPicture(true);
        var kept = Ids(service);
        _clock.Now = _clock.Now.AddDays(30);

        await service.RefreshAsync();

        Assert.Equal(kept, Ids(service));
        Assert.All(Files(service), f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task Cleaning_up_spares_every_picture_on_screen_and_favorites_take_any_of_them()
    {
        var service = Create();
        await service.RefreshAsync();
        await service.NextAsync();
        var current = Files(service);

        Assert.True(File.Exists(service.SaveFavorite(service.OnScreen[1])));
        var found = await service.FindCleanupAsync(null);
        Assert.Equal(2, await service.DeleteAsync(found));

        Assert.Equal(current.Order(), Directory.GetFiles(Path.Combine(_root, "images")).Order());
    }

    [Fact]
    public async Task A_new_display_is_set_by_the_next_refresh_if_setting_it_failed()
    {
        var service = Create();
        await service.RefreshAsync();
        _setter.Displays = 3;
        _setter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReapplyAsync());

        _setter.Fail = false;
        await service.RefreshAsync();

        Assert.Equal(3, _setter.Screens.Distinct().Count());
        Assert.Equal(Files(service), _setter.Screens);
    }

    [Fact]
    public async Task Turning_the_option_off_is_retried_if_setting_the_screen_failed()
    {
        var service = Create();
        await service.RefreshAsync();
        await service.UpdateSettingsAsync(s => s with { PicturePerDisplay = false });
        _setter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReapplyAsync());

        _setter.Fail = false;
        await service.RefreshAsync();

        Assert.Single(_setter.Screens.Distinct());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Next_after_hiding_a_daily_picture_changes_every_display(int hidden)
    {
        _daily.Photos = ["20261226", "20261225", "20261224", "20261223", "20261222", "20261221"];
        var service = Create("daily");
        await service.RefreshAsync();
        await service.HideAsync(service.OnScreen[hidden]);
        var before = Ids(service);

        await service.NextAsync();

        Assert.Empty(Ids(service).Intersect(before));
    }

    [Fact]
    public async Task Going_back_to_fewer_pictures_than_displays_fills_the_rest_at_once()
    {
        _setter.Displays = 1;
        var service = Create();
        await service.RefreshAsync();
        var first = service.State.PhotoId;
        await service.NextAsync();
        _setter.Displays = 2;

        await service.PreviousAsync();

        Assert.Equal(first, Ids(service)[0]);
        Assert.Equal(2, _setter.Screens.Distinct().Count());
        var shown = Ids(service);
        await service.RefreshAsync();
        Assert.Equal(shown, Ids(service));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Hiding_leaves_the_pictures_held_for_disconnected_displays(int connected)
    {
        _setter.Displays = 3;
        var service = Create();
        await service.RefreshAsync();
        var all = Ids(service);
        _setter.Displays = connected;
        await service.ReapplyAsync();

        await service.HideAsync();
        _setter.Displays = 3;
        await service.ReapplyAsync();

        Assert.Equal(all.Skip(1), Ids(service).Skip(1));
        Assert.NotEqual(all[0], Ids(service)[0]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_kept_picture_whose_file_is_gone_is_the_only_one_replaced(int gone)
    {
        var service = Create(hours: 1);
        await service.RefreshAsync();
        service.SetKeepPicture(true);
        var before = Ids(service);
        File.Delete(Files(service)[gone]);
        _clock.Now = _clock.Now.AddDays(1);

        await service.RefreshAsync();

        Assert.NotEqual(before[gone], Ids(service)[gone]);
        Assert.Equal(before[1 - gone], Ids(service)[1 - gone]);
        Assert.Equal(Files(service), _setter.Screens);
    }

    [Fact]
    public async Task Displays_that_cannot_be_counted_count_as_one_and_the_saved_pictures_stay()
    {
        var service = Create();
        await service.RefreshAsync();
        var both = Ids(service);
        _setter.FailCount = true;

        await service.ReapplyAsync();
        await service.RefreshAsync();

        Assert.Equal(both.Take(1), Ids(service));
        Assert.Single(_setter.Screens.Distinct());
        Assert.Equal(2, service.State.Shown.Count);

        _setter.FailCount = false;
        await service.RefreshAsync();
        Assert.Equal(both, Ids(service));
        Assert.Equal(Files(service), _setter.Screens);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_display_change_whose_set_failed_is_retried_by_the_next_refresh(int connected)
    {
        var service = Create();
        await service.RefreshAsync();
        _setter.Displays = 1;
        await service.ReapplyAsync();
        if (connected == 1)
        {
            _setter.Displays = 2;
            await service.ReapplyAsync();
        }

        // Nothing saved changes for a display that returns or goes, so only the failed set says to try again.
        _setter.Displays = connected;
        _setter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReapplyAsync());
        var applied = _setter.Applied.Count;

        _setter.Fail = false;
        await service.RefreshAsync();

        Assert.Equal(applied + 1, _setter.Applied.Count);
        Assert.Equal(Files(service), _setter.Screens);
    }

    [Fact]
    public async Task Going_back_shows_the_restored_picture_before_asking_for_more()
    {
        _setter.Displays = 1;
        var service = Create();
        await service.RefreshAsync();
        var first = service.State.PhotoId;
        await service.NextAsync();
        _setter.Displays = 2;
        var held = new TaskCompletionSource();
        _pool.Hold = held.Task;

        var going = service.PreviousAsync();
        while (service.State.PhotoId != first && !going.IsCompleted)
        {
            await Task.Delay(10);
        }

        Assert.False(going.IsCompleted);
        Assert.Equal(first, service.State.PhotoId);
        Assert.Single(_setter.Screens.Distinct());

        held.SetResult();
        await going;
        Assert.Equal(2, _setter.Screens.Distinct().Count());
        Assert.Equal(Files(service), _setter.Screens);
    }

    [Fact]
    public async Task A_kept_set_with_nothing_left_but_hidden_pictures_is_replaced()
    {
        var service = Create(hours: 1);
        await service.RefreshAsync();
        service.SetKeepPicture(true);
        var other = service.OnScreen[1];
        File.Delete(Files(service)[0]);
        File.WriteAllText(Path.Combine(_root, "hidden.json"), $"[\"pool:{other.PhotoId}\"]");
        _clock.Now = _clock.Now.AddDays(1);

        await service.RefreshAsync();

        Assert.DoesNotContain(other.PhotoId, Ids(service));
        Assert.Equal(Files(service), _setter.Screens);
        Assert.All(Files(service), f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task A_screen_still_unset_is_set_even_when_the_due_change_fails()
    {
        var service = Create(hours: 1);
        await service.RefreshAsync();
        _setter.Displays = 1;
        _setter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReapplyAsync());
        _setter.Fail = false;
        _pool.Error = new SourceException("Offline.");
        _clock.Now = _clock.Now.AddHours(2);
        var applied = _setter.Applied.Count;

        await Assert.ThrowsAsync<SourceException>(() => service.RefreshAsync());

        Assert.Equal(applied + 1, _setter.Applied.Count);
    }

    [Fact]
    public async Task A_state_saved_before_this_option_still_loads()
    {
        var service = Create();
        File.WriteAllText(Path.Combine(_root, "state.json"),
            """{"SourceId":"pool","PhotoId":"a","FileName":"pool-0.jpg","Earlier":[{"SourceId":"pool","PhotoId":"b","FileName":"pool-1.jpg","Title":"","Credit":"","Description":""}],"More":null}""");

        Assert.Equal("a", Assert.Single(service.State.Shown).PhotoId);
        Assert.Null(service.State.Earlier[0].More);
        await service.NextAsync();
        Assert.Equal(2, Ids(service).Length);
    }
}
