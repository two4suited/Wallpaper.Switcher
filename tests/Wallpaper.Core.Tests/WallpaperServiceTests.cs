using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public sealed class WallpaperServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly FakeSetter _setter = new();
    private readonly FakeClock _clock = new();
    private readonly FakeSource _daily = new("daily", true, "20261226", "20261225");
    private readonly FakeSource _pool = new("pool", false, "a", "b", "c");

    private WallpaperService Create() => new(new HttpClient(new FakeHandler(_ => FakeHandler.Image())), _setter,
        [_daily, _pool], _root, Path.Combine(_root, "favorites"), _clock);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_pool_changes_once_a_day_without_repeats()
    {
        var service = Create();
        var shown = new List<string>();
        await service.SelectSourceAsync("pool");
        shown.Add(service.State.PhotoId!);

        await service.RefreshAsync();
        Assert.Single(_setter.Applied);
        Assert.Equal(1, _pool.Fetches);

        for (var day = 0; day < 2; day++)
        {
            _clock.Now = _clock.Now.AddDays(1);
            await service.RefreshAsync();
            shown.Add(service.State.PhotoId!);
        }

        Assert.Equal(["a", "b", "c"], shown.Order());

        _clock.Now = _clock.Now.AddDays(1);
        await service.RefreshAsync();
        Assert.Equal(shown[0], service.State.PhotoId);
    }

    [Fact]
    public async Task A_daily_source_changes_only_for_a_newer_picture()
    {
        var service = Create();
        await service.RefreshAsync();
        await service.NextAsync();
        await service.RefreshAsync();
        Assert.Equal("20261225", service.State.PhotoId);

        _daily.Photos = ["20261225"];
        await service.RefreshAsync();
        Assert.Equal(2, _setter.Applied.Count);

        _daily.Photos = ["20261227", "20261226"];
        await service.RefreshAsync();
        Assert.Equal("20261227", service.State.PhotoId);
    }

    [Fact]
    public async Task The_chosen_source_is_remembered()
    {
        await Create().SelectSourceAsync("pool");

        Assert.Equal("pool", Settings.Load(Create().SettingsPath).Source);
    }

    [Fact]
    public async Task A_failed_apply_is_retried()
    {
        var service = Create();
        _setter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RefreshAsync());

        _setter.Fail = false;
        await service.RefreshAsync();

        Assert.Single(_setter.Applied);
    }

    [Fact]
    public async Task A_broken_settings_file_is_not_overwritten()
    {
        var service = Create();
        File.WriteAllText(service.SettingsPath, "{ nope");

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => service.SelectSourceAsync("pool"));

        Assert.Equal("{ nope", File.ReadAllText(service.SettingsPath));
    }

    [Fact]
    public async Task Saves_the_current_image_as_a_favorite()
    {
        var service = Create();
        Assert.Null(service.SaveFavorite());

        await service.RefreshAsync();

        Assert.True(File.Exists(service.SaveFavorite()));
    }

    [Fact]
    public async Task Keeps_only_the_newest_downloads()
    {
        _pool.Photos = [.. Enumerable.Range(0, 20).Select(i => i.ToString())];
        var service = Create();
        await service.SelectSourceAsync("pool");

        for (var i = 0; i < 19; i++)
        {
            await service.NextAsync();
        }

        Assert.Equal(14, Directory.GetFiles(Path.Combine(_root, "images")).Length);
        Assert.True(File.Exists(_setter.Applied[^1]));
    }
}
