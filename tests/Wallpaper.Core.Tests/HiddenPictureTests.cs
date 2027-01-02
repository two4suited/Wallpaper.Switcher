using Wallpaper.Core;
using Wallpaper.Core.Sources;

namespace Wallpaper.Core.Tests;

public sealed class HiddenPictureTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeSetter _setter = new();
    private readonly FakeClock _clock = new();
    private readonly FakeSource _daily = new("daily", true, "20261226", "20261225", "20261224");
    private readonly FakeSource _pool = new("pool", false, "a", "b", "c");

    // Pictures whose address ends in one of these don't download.
    private readonly List<string> _broken = [];

    private WallpaperService Create(params IPhotoSource[] sources) => new(new HttpClient(new FakeHandler(request =>
            _broken.Any(b => request.RequestUri!.AbsoluteUri.EndsWith(b, StringComparison.Ordinal))
                ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
                : FakeHandler.Image())),
        _setter, sources.Length > 0 ? sources : [_daily, _pool], _root, Path.Combine(_root, "favorites"), _clock);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static async Task Use(WallpaperService service, string sources)
    {
        await service.UpdateSettingsAsync(s => s with { Source = sources });
        await service.NextAsync();
    }

    [Fact]
    public async Task A_hidden_picture_is_not_chosen_again_even_after_a_restart()
    {
        var service = Create();
        await Use(service, "pool");
        var hidden = service.State.PhotoId;

        await service.HideAsync();
        Assert.NotEqual(hidden, service.State.PhotoId);

        var restarted = Create();
        for (var i = 0; i < 8; i++)
        {
            await restarted.NextAsync();
            Assert.NotEqual(hidden, restarted.State.PhotoId);
        }
    }

    [Fact]
    public async Task Hiding_todays_picture_moves_to_an_older_one_and_keeps_it_away()
    {
        var service = Create();
        await service.RefreshAsync();

        await service.HideAsync();
        Assert.Equal("20261225", service.State.PhotoId);

        await service.RefreshAsync();
        await service.NextAsync();
        await service.NextAsync();
        Assert.NotEqual("20261226", service.State.PhotoId);

        _daily.Photos = ["20261227", "20261226"];
        await service.RefreshAsync();
        Assert.Equal("20261227", service.State.PhotoId);
    }

    [Fact]
    public async Task A_source_with_only_hidden_pictures_loses_its_turn()
    {
        _pool.Photos = ["a"];
        var service = Create();
        await Use(service, "pool");
        await service.UpdateSettingsAsync(s => s with { Source = "daily,pool" });

        await service.HideAsync();
        Assert.Equal("daily", service.State.SourceId);

        await service.NextAsync();
        Assert.Equal("daily", service.State.SourceId);
    }

    [Fact]
    public async Task With_nothing_else_to_show_the_picture_stays_hidden_and_is_replaced_later()
    {
        _pool.Photos = ["a"];
        var service = Create();
        await Use(service, "pool");

        await Assert.ThrowsAsync<SourceException>(() => service.HideAsync());
        Assert.Single(_setter.Applied);

        _pool.Photos = ["a", "b"];
        await service.RefreshAsync();
        Assert.Equal("b", service.State.PhotoId);
    }

    [Fact]
    public async Task Clearing_the_list_brings_pictures_back()
    {
        _pool.Photos = ["a", "b"];
        var service = Create();
        await Use(service, "pool");
        var hidden = service.State.PhotoId;
        await service.HideAsync();

        Assert.Equal(1, await service.ClearHiddenAsync());
        Assert.Equal(0, await service.ClearHiddenAsync());

        await service.NextAsync();
        Assert.Equal(hidden, service.State.PhotoId);
    }

    [Fact]
    public async Task Hiding_before_anything_is_shown_does_nothing()
    {
        var service = Create();

        await service.HideAsync();

        Assert.Empty(_setter.Applied);
        Assert.Equal(0, await service.ClearHiddenAsync());
    }

    [Fact]
    public async Task Hiding_an_older_daily_picture_steps_further_back()
    {
        var service = Create();
        await service.RefreshAsync();
        await service.NextAsync();

        await service.HideAsync();
        Assert.Equal("20261224", service.State.PhotoId);

        // The oldest has nothing before it, so it wraps to the newest.
        await service.HideAsync();
        Assert.Equal("20261226", service.State.PhotoId);
    }

    [Theory]
    [InlineData("daily")]
    [InlineData("daily,pool")]
    public async Task A_hidden_picture_is_replaced_even_if_the_next_newest_wont_download(string sources)
    {
        var service = Create();
        await service.UpdateSettingsAsync(s => s with { Source = sources });
        await service.RefreshAsync();
        Assert.Equal("20261226", service.State.PhotoId);
        _pool.Error = new SourceException("Down.");
        _broken.AddRange(["20261225.jpg", "20261224.jpg"]);
        await Assert.ThrowsAnyAsync<Exception>(() => service.HideAsync());

        _broken.Remove("20261224.jpg");
        await service.RefreshAsync();

        Assert.Equal("20261224", service.State.PhotoId);
    }

    [Fact]
    public async Task Two_quick_hides_hide_only_one_picture()
    {
        var service = Create();
        await Use(service, "pool");
        var release = new TaskCompletionSource();
        _setter.Hold = release.Task;

        var first = service.HideAsync();
        var second = service.HideAsync();
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(2, _setter.Applied.Count);
        Assert.Equal(1, await service.ClearHiddenAsync());
    }

    [Fact]
    public async Task A_damaged_list_is_replaced_and_a_copy_kept()
    {
        var path = Path.Combine(_root, "hidden.json");
        var service = Create();
        await Use(service, "pool");
        File.WriteAllText(path, "{ nope");

        await service.HideAsync();

        Assert.Equal("{ nope", File.ReadAllText(path + ".bak"));
        Assert.Equal(1, await service.ClearHiddenAsync());
    }

    [Fact]
    public async Task Source_ids_that_differ_only_in_case_are_different_pictures()
    {
        _pool.Photos = ["a", "A"];
        var service = Create();
        await Use(service, "pool");
        var hidden = service.State.PhotoId;

        await service.HideAsync();

        Assert.NotEqual(hidden, service.State.PhotoId);
    }

    [Fact]
    public async Task A_folder_picture_stays_hidden_when_only_the_case_of_its_name_changes()
    {
        var folder = Path.Combine(_root, "mine");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "one.jpg"), "x");
        File.WriteAllText(Path.Combine(folder, "two.jpg"), "x");
        var service = Create(new FolderSource(folder));
        await service.RefreshAsync();
        var hidden = service.State.PhotoId!;
        await service.HideAsync();

        File.Move(Path.Combine(folder, hidden), Path.Combine(folder, hidden.ToUpperInvariant()));

        for (var i = 0; i < 3; i++)
        {
            await service.NextAsync();
            Assert.False(hidden.Equals(service.State.PhotoId, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Hiding_a_kept_picture_keeps_the_one_that_replaces_it()
    {
        var service = Create();
        await Use(service, "pool");
        await service.SetKeepPictureAsync(true);
        var hidden = service.State.PhotoId;

        await service.HideAsync();
        var replacement = service.State.PhotoId;
        _clock.Now = _clock.Now.AddDays(1);
        await service.RefreshAsync();

        Assert.NotEqual(hidden, replacement);
        Assert.Equal(replacement, service.State.PhotoId);
        Assert.True(Settings.Load(service.SettingsPath).KeepPicture);
    }

    [Fact]
    public async Task A_keep_does_not_leave_a_hidden_picture_on_screen()
    {
        _pool.Photos = ["a"];
        var service = Create();
        await Use(service, "pool");
        await service.SetKeepPictureAsync(true);
        await Assert.ThrowsAsync<SourceException>(() => service.HideAsync());

        _pool.Photos = ["a", "b"];
        await service.RefreshAsync();

        Assert.Equal("b", service.State.PhotoId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_keep_ticked_during_an_automatic_change_holds_unless_the_picture_is_hidden(bool hiddenOnScreen)
    {
        _pool.Photos = ["a"];
        var service = Create();
        await Use(service, "pool");
        if (hiddenOnScreen)
        {
            await Assert.ThrowsAsync<SourceException>(() => service.HideAsync());
        }

        _pool.Photos = ["a", "b"];
        _clock.Now = _clock.Now.AddDays(1);
        var release = new TaskCompletionSource();
        _pool.Hold = release.Task;
        var change = service.RefreshAsync();
        var keep = service.SetKeepPictureAsync(true);
        release.SetResult();
        await Task.WhenAll(change, keep);

        Assert.Equal(hiddenOnScreen ? "b" : "a", service.State.PhotoId);
    }

    [Fact]
    public async Task A_hidden_picture_is_not_something_to_go_back_to()
    {
        var service = Create();
        await Use(service, "pool");
        var first = service.State.PhotoId;
        await service.NextAsync();
        var hidden = service.State.PhotoId;

        await service.HideAsync();

        await service.PreviousAsync();
        Assert.Equal(first, service.State.PhotoId);
        Assert.NotEqual(hidden, service.State.PhotoId);
        Assert.False(service.CanGoBack);
    }

    [Fact]
    public async Task Previous_passes_over_hidden_pictures()
    {
        var service = Create();
        await Use(service, "pool");
        var first = service.State.PhotoId!;
        await service.NextAsync();

        // As if hidden while something else was on screen, so it is still among the earlier pictures.
        File.WriteAllText(Path.Combine(_root, "hidden.json"), $"[\"pool:{first}\"]");

        Assert.False(service.CanGoBack);
        var shown = service.State.PhotoId;
        await service.PreviousAsync();
        Assert.Equal(shown, service.State.PhotoId);
    }

    [Fact]
    public async Task A_picture_hidden_while_it_was_being_replaced_is_not_gone_back_to()
    {
        var service = Create();
        await Use(service, "pool");
        var hidden = service.State.PhotoId;
        var release = new TaskCompletionSource();
        _setter.Hold = release.Task;

        var change = service.NextAsync();
        var hide = service.HideAsync();
        release.SetResult();
        await Task.WhenAll(change, hide);

        Assert.NotEqual(hidden, service.State.PhotoId);
        Assert.False(service.CanGoBack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_users_own_pictures_are_hidden_not_deleted(bool stateFromOlderVersion)
    {
        var folder = Path.Combine(_root, "mine");
        Directory.CreateDirectory(folder);
        var files = new[] { Path.Combine(folder, "one.jpg"), Path.Combine(folder, "two.jpg") };
        foreach (var file in files)
        {
            File.WriteAllText(file, "x");
        }

        var service = Create(new FolderSource(folder));
        await service.RefreshAsync();
        var hidden = service.State.PhotoId;
        if (stateFromOlderVersion)
        {
            (service.State with { HiddenKey = null }).Save(Path.Combine(_root, "state.json"));
        }

        await service.HideAsync();

        Assert.All(files, f => Assert.True(File.Exists(f)));
        Assert.NotEqual(hidden, service.State.PhotoId);
        await Assert.ThrowsAsync<SourceException>(() => service.HideAsync());
        Assert.All(files, f => Assert.True(File.Exists(f)));
    }
}
