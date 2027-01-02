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

    private WallpaperService Create(params IPhotoSource[] sources) => new(new HttpClient(new FakeHandler(_ => FakeHandler.Image())),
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
