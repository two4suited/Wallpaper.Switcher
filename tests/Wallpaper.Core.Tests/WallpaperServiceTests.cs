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
        await UsePool(service);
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
        await UsePool(Create());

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

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => service.RefreshAsync());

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
    public async Task Pictures_not_shown_for_a_week_are_deleted_by_default()
    {
        var service = Create();
        await UsePool(service);
        var old = _setter.Applied[^1];
        _clock.Now = _clock.Now.AddDays(1);
        await service.RefreshAsync();
        _clock.Now = _clock.Now.AddDays(8);

        await service.RefreshAsync();

        Assert.False(File.Exists(old));
        Assert.Equal(_setter.Applied.TakeLast(2).Order(), Directory.GetFiles(Path.Combine(_root, "images")).Order());
    }

    [Fact]
    public async Task Cleaning_up_spares_the_wallpaper_favorites_and_other_files()
    {
        var service = Create();
        await UsePool(service);
        var favorite = service.SaveFavorite()!;
        var own = Path.Combine(_root, "favorites", "mine.jpg");
        File.WriteAllText(own, "x");
        await service.NextAsync();
        var current = _setter.Applied[^1];

        var found = await service.FindCleanupAsync(null);
        Assert.Equal([_setter.Applied[0]], found.Files);
        Assert.Equal(1, await service.DeleteAsync(found));
        Assert.True(File.Exists(current) && File.Exists(favorite) && File.Exists(own));

        var withFavorites = await service.FindCleanupAsync(null, favorites: true);
        Assert.Equal([favorite], withFavorites.Files);
    }

    [Fact]
    public async Task Changing_the_picture_size_sets_the_same_picture_again()
    {
        var service = Create();
        await service.ReapplyAsync();
        Assert.Empty(_setter.Applied);

        await UsePool(service);
        Assert.False(_setter.Filled);

        await service.UpdateSettingsAsync(s => s with { FillScreen = true });
        await service.ReapplyAsync();

        Assert.True(_setter.Filled);
        Assert.Equal(_setter.Applied[0], _setter.Applied[1]);

        await service.NextAsync();
        Assert.True(_setter.Filled);
    }

    [Fact]
    public async Task Setting_the_picture_again_fetches_nothing_and_keeps_the_state()
    {
        var service = Create();
        await UsePool(service);
        var before = service.State;
        var fetches = _pool.Fetches;

        _clock.Now = _clock.Now.AddDays(2);
        await service.ReapplyAsync();

        Assert.Equal(fetches, _pool.Fetches);
        Assert.Equal(before.PhotoId, service.State.PhotoId);
        Assert.Equal(before.ChangedOn, service.State.ChangedOn);
        Assert.Equal(before.History, service.State.History);
        Assert.Equal(_setter.Applied[0], _setter.Applied[1]);
    }

    private static async Task UsePool(WallpaperService service)
    {
        new Settings { Source = "pool" }.Save(service.SettingsPath);
        await service.RefreshAsync();
    }

    [Fact]
    public async Task Several_sources_take_turns_one_a_day()
    {
        var service = Create();
        new Settings { Source = "daily,pool" }.Save(service.SettingsPath);
        await service.RefreshAsync();
        Assert.Equal("20261226", service.State.PhotoId);

        await service.RefreshAsync();
        Assert.Single(_setter.Applied);

        _clock.Now = _clock.Now.AddDays(1);
        await service.RefreshAsync();
        Assert.Equal("pool", service.State.SourceId);

        await service.NextAsync();
        Assert.Equal("20261225", service.State.PhotoId);
    }

    [Fact]
    public async Task A_source_that_fails_is_skipped()
    {
        var service = Create();
        _daily.Photos = [];
        new Settings { Source = "daily,pool" }.Save(service.SettingsPath);

        await service.RefreshAsync();
        await service.NextAsync();

        Assert.Equal("pool", service.State.SourceId);
        Assert.Equal(2, _setter.Applied.Count);

        _pool.Photos = [];
        await Assert.ThrowsAsync<SourceException>(() => service.NextAsync());
    }

    [Fact]
    public async Task A_feed_that_cannot_be_read_is_skipped()
    {
        var service = Create();
        _daily.Error = new System.Xml.XmlException("not a feed");
        new Settings { Source = "daily,pool" }.Save(service.SettingsPath);

        await service.RefreshAsync();

        Assert.Equal("pool", service.State.SourceId);
    }

    [Fact]
    public async Task Leaving_one_daily_source_does_not_bring_back_a_seen_picture()
    {
        var service = Create();
        new Settings { Source = "daily" }.Save(service.SettingsPath);
        await service.RefreshAsync();
        new Settings { Source = "daily,pool" }.Save(service.SettingsPath);
        await service.NextAsync();
        await service.NextAsync();
        Assert.Equal("20261225", service.State.PhotoId);

        new Settings { Source = "daily" }.Save(service.SettingsPath);
        await service.RefreshAsync();

        Assert.Equal("20261225", service.State.PhotoId);
    }

    [Theory]
    [InlineData("pool")]
    [InlineData("bing-like")]
    [InlineData("pool,bing-like")]
    public async Task A_kept_picture_stays_through_daily_changes_and_cleanup(string sources)
    {
        var daily = new FakeSource("bing-like", true, "20261226");
        WallpaperService Start() => new(new HttpClient(new FakeHandler(_ => FakeHandler.Image())), _setter,
            [daily, _pool], _root, Path.Combine(_root, "favorites"), _clock);
        var service = Start();
        await service.UpdateSettingsAsync(s => s with { Source = sources });
        await service.RefreshAsync();
        await service.UpdateSettingsAsync(s => s with { KeepPicture = true });
        var kept = _setter.Applied[^1];

        _clock.Now = _clock.Now.AddDays(30);
        daily.Photos = ["20270125", "20261226"];
        var restarted = Start();
        await restarted.RefreshAsync();

        Assert.Single(_setter.Applied);
        Assert.True(File.Exists(kept));

        await restarted.ReapplyAsync();
        Assert.Equal(kept, _setter.Applied[^1]);
    }

    [Fact]
    public async Task Next_wallpaper_keeps_the_new_picture_instead()
    {
        var service = Create();
        await UsePool(service);
        await service.UpdateSettingsAsync(s => s with { KeepPicture = true });
        var first = _setter.Applied[^1];

        await service.NextAsync();
        var second = _setter.Applied[^1];
        Assert.NotEqual(first, second);

        _clock.Now = _clock.Now.AddDays(8);
        await service.RefreshAsync();

        Assert.Equal(2, _setter.Applied.Count);
        Assert.True(File.Exists(second));

        await service.UpdateSettingsAsync(s => s with { KeepPicture = false });
        await service.RefreshAsync();
        Assert.Equal(3, _setter.Applied.Count);
    }

    [Fact]
    public async Task A_kept_picture_that_has_gone_is_replaced_once()
    {
        var service = Create();
        await UsePool(service);
        await service.UpdateSettingsAsync(s => s with { KeepPicture = true });
        File.Delete(_setter.Applied[^1]);
        _clock.Now = _clock.Now.AddDays(1);

        await service.RefreshAsync();

        Assert.Equal(2, _setter.Applied.Count);

        _clock.Now = _clock.Now.AddDays(1);
        await service.RefreshAsync();
        Assert.Equal(2, _setter.Applied.Count);
    }

    [Theory]
    [InlineData("pool")]
    [InlineData("daily")]
    [InlineData("pool,daily")]
    public async Task Keeping_during_a_scheduled_change_leaves_the_picture(string sources)
    {
        using var download = new HeldDownload();
        var service = download.Service(this);
        await service.UpdateSettingsAsync(s => s with { Source = sources });
        await service.RefreshAsync();
        var state = File.ReadAllText(Path.Combine(_root, "state.json"));
        _clock.Now = _clock.Now.AddDays(1);
        _daily.Photos = ["20261227", "20261226"];

        await download.KeepDuring(service, service.RefreshAsync);

        Assert.Single(_setter.Applied);
        Assert.Equal(state, File.ReadAllText(Path.Combine(_root, "state.json")));
        Assert.True(Settings.Load(service.SettingsPath).KeepPicture);
    }

    [Fact]
    public async Task Keeping_during_Next_wallpaper_keeps_the_new_picture()
    {
        using var download = new HeldDownload();
        var service = download.Service(this);
        await UsePool(service);

        await download.KeepDuring(service, service.NextAsync);
        _clock.Now = _clock.Now.AddDays(1);
        await service.RefreshAsync();

        Assert.Equal(2, _setter.Applied.Count);
        Assert.True(Settings.Load(service.SettingsPath).KeepPicture);
    }

    // Holds a download back, so something can happen in the middle of a change.
    private sealed class HeldDownload : IDisposable
    {
        private readonly ManualResetEventSlim _started = new();
        private readonly ManualResetEventSlim _release = new();
        private bool _hold;

        public WallpaperService Service(WallpaperServiceTests test) => new(new HttpClient(new FakeHandler(_ =>
        {
            if (_hold)
            {
                _started.Set();
                Assert.True(_release.Wait(TimeSpan.FromSeconds(10)));
            }

            return FakeHandler.Image();
        })), test._setter, [test._daily, test._pool], test._root, Path.Combine(test._root, "favorites"), test._clock);

        public async Task KeepDuring(WallpaperService service, Func<CancellationToken, Task> change)
        {
            _hold = true;
            var changing = Task.Run(() => change(CancellationToken.None));
            Assert.True(_started.Wait(TimeSpan.FromSeconds(10)));
            var keeping = service.SetKeepPictureAsync(true);
            _release.Set();
            await Task.WhenAll(changing, keeping);
        }

        public void Dispose()
        {
            _started.Dispose();
            _release.Dispose();
        }
    }

    [Fact]
    public async Task Keeping_pictures_keeps_them()
    {
        var service = Create();
        new Settings { Source = "pool", CleanupDays = 0 }.Save(service.SettingsPath);
        await service.RefreshAsync();
        _clock.Now = _clock.Now.AddDays(40);

        await service.RefreshAsync();

        Assert.Equal(2, Directory.GetFiles(Path.Combine(_root, "images")).Length);
    }

    private WallpaperService Create(Func<HttpRequestMessage, HttpResponseMessage> respond, IPhotoSource source) =>
        new(new HttpClient(new FakeHandler(respond)), _setter, [source], _root, Path.Combine(_root, "favorites"), _clock);

    [Fact]
    public async Task A_download_that_is_not_an_image_changes_nothing_and_is_retried()
    {
        var broken = Create(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("<html>") }, _pool);
        await Assert.ThrowsAsync<SourceException>(() => broken.RefreshAsync());
        Assert.Empty(_setter.Applied);
        Assert.Null(broken.State.PhotoId);

        await UsePool(Create());

        Assert.Single(_setter.Applied);
    }

    [Fact]
    public async Task An_empty_source_is_reported()
    {
        _pool.Photos = [];

        await Assert.ThrowsAsync<SourceException>(() => Create(_ => FakeHandler.Image(), _pool).RefreshAsync());
    }

    [Fact]
    public async Task A_replaced_local_photo_is_copied_again()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "mine")).FullName;
        var file = Path.Combine(folder, "a.jpg");
        File.WriteAllBytes(file, [1]);
        var service = Create(_ => FakeHandler.Image(), new Wallpaper.Core.Sources.FolderSource(folder));
        await service.NextAsync();

        File.WriteAllBytes(file, [2, 3]);
        await service.NextAsync();

        Assert.NotEqual(_setter.Applied[0], _setter.Applied[1]);
        Assert.Equal([2, 3], File.ReadAllBytes(_setter.Applied[1]));
    }

    private static HttpResponseMessage Png(int width, int height)
    {
        var bytes = new byte[24];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }.CopyTo(bytes, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new("image/png");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = content };
    }

    [Theory]
    [InlineData(1206, 491, 3840, 2160, "b")]
    [InlineData(1920, 1080, 3840, 2160, "a")] // today's picture only has to be Full HD
    [InlineData(1920, 1080, 800, 600, "a")]
    public async Task Small_pictures_give_way_to_larger_ones(int aWidth, int aHeight, int bWidth, int bHeight, string expected)
    {
        _daily.Photos = ["a", "b"];
        var service = Create(r => r.RequestUri!.AbsolutePath == "/a.jpg" ? Png(aWidth, aHeight) : Png(bWidth, bHeight), _daily);

        await service.RefreshAsync();

        Assert.Equal(expected, service.State.PhotoId);
    }

    [Fact]
    public async Task A_picture_that_fails_to_download_is_passed_over()
    {
        _daily.Photos = ["a", "b"];
        var service = Create(r => r.RequestUri!.AbsolutePath == "/a.jpg"
            ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
            : FakeHandler.Image(), _daily);

        await service.RefreshAsync();

        Assert.Equal("b", service.State.PhotoId);
    }

    [Fact]
    public async Task Todays_picture_is_tried_again_after_a_failed_download()
    {
        var down = true;
        _daily.Photos = ["2", "1"];
        var service = Create(r => down && r.RequestUri!.AbsolutePath == "/2.jpg"
            ? new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)
            : FakeHandler.Image(), _daily);
        await service.RefreshAsync();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => service.RefreshAsync());
        Assert.Equal("1", service.State.PhotoId);
        Assert.Single(_setter.Applied);

        down = false;
        await service.RefreshAsync();

        Assert.Equal("2", service.State.PhotoId);
    }

    [Fact]
    public async Task Todays_full_hd_picture_beats_an_older_larger_one()
    {
        _daily.Photos = ["a", "b"];
        var service = Create(r => r.RequestUri!.AbsolutePath == "/a.jpg" ? Png(1920, 1543 - 400) : Png(3840, 2160), _daily);

        await service.RefreshAsync();

        Assert.Equal("a", service.State.PhotoId);
    }

    [Fact]
    public async Task An_older_picture_is_not_brought_back_when_todays_is_too_small()
    {
        _daily.Photos = ["b"];
        var service = Create(r => r.RequestUri!.AbsolutePath == "/b.jpg" ? Png(3840, 2160) : Png(800, 600), _daily);
        await service.RefreshAsync();

        _daily.Photos = ["c", "b"];
        await service.RefreshAsync();

        Assert.Single(_setter.Applied);
        Assert.Equal("c", service.State.NewestSeenId);
    }

    [Theory]
    [InlineData(3000, 4500)]
    [InlineData(9000, 2000)]
    public async Task Tall_and_very_wide_pictures_are_passed_over(int width, int height)
    {
        _daily.Photos = ["a", "b"];
        var service = Create(r => r.RequestUri!.AbsolutePath == "/a.jpg" ? Png(width, height) : Png(3840, 2160), _daily);

        await service.RefreshAsync();

        Assert.Equal("b", service.State.PhotoId);
    }

    [Fact]
    public async Task An_unavailable_picture_of_the_day_does_not_cycle_older_ones()
    {
        _daily.Photos = ["4", "3", "2", "1"];
        var service = Create(r => r.RequestUri!.AbsolutePath == "/5.jpg"
            ? new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)
            : FakeHandler.Image(), _daily);
        await service.RefreshAsync();

        _daily.Photos = ["5", "4", "3", "2", "1"];
        for (var tick = 0; tick < 3; tick++)
        {
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => service.RefreshAsync());
        }

        Assert.Single(_setter.Applied);

        await service.NextAsync();
        Assert.Equal("3", service.State.PhotoId);
        Assert.Equal("4", service.State.NewestSeenId);
    }

    [Fact]
    public async Task An_oversized_picture_of_the_day_is_passed_over_even_without_a_stated_length()
    {
        _daily.Photos = ["2", "1"];
        var service = Create(r =>
        {
            if (r.RequestUri!.AbsolutePath != "/2.jpg")
            {
                return FakeHandler.Image();
            }

            var content = new StreamContent(new Endless());
            content.Headers.ContentType = new("image/jpeg");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = content };
        }, _daily);

        await service.RefreshAsync();

        Assert.Equal("1", service.State.PhotoId);
        Assert.Equal("2", service.State.NewestSeenId);
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "images")));
    }

    // 50 MB and no length.
    private sealed class Endless : Stream
    {
        private long _left = 50_000_000;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, _left);
            _left -= n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Nothing_downloaded_is_deleted_when_the_state_cannot_be_read()
    {
        var service = Create();
        await UsePool(service);
        File.WriteAllText(Path.Combine(_root, "state.json"), "{");

        Assert.Empty((await service.FindCleanupAsync(null)).Files);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(-5)]
    public async Task An_odd_number_of_days_keeps_pictures_and_still_changes_wallpaper(int days)
    {
        var service = Create();
        new Settings { Source = "pool", CleanupDays = days }.Save(service.SettingsPath);
        await service.RefreshAsync();
        _clock.Now = _clock.Now.AddDays(40);

        await service.RefreshAsync();

        Assert.Equal(2, Directory.GetFiles(Path.Combine(_root, "images")).Length);
    }

    [Fact]
    public async Task A_picture_long_on_screen_is_not_deleted_as_soon_as_it_is_replaced()
    {
        var service = Create();
        await UsePool(service);
        var first = _setter.Applied[^1];
        _clock.Now = _clock.Now.AddDays(8);

        await service.NextAsync();

        Assert.True(File.Exists(first));
    }

    [Fact]
    public async Task A_folder_used_for_photos_is_left_alone()
    {
        var service = Create();
        await UsePool(service);
        var favorite = service.SaveFavorite()!;
        await service.UpdateSettingsAsync(s => s with { PhotoFolder = Path.GetDirectoryName(favorite)! });

        Assert.DoesNotContain(favorite, (await service.FindCleanupAsync(null, favorites: true)).Files);
    }

    [Fact]
    public async Task A_null_photo_folder_in_the_file_does_not_stop_the_wallpaper()
    {
        var service = Create();
        File.WriteAllText(service.SettingsPath, """{"Source":"pool","PhotoFolder":null}""");

        await service.RefreshAsync();

        Assert.Single(_setter.Applied);
    }

    [Fact]
    public async Task Nothing_listed_is_deleted_if_the_state_is_lost_before_confirming()
    {
        var service = Create();
        await UsePool(service);
        await service.NextAsync();
        var found = await service.FindCleanupAsync(null);
        File.WriteAllText(Path.Combine(_root, "state.json"), "{");

        Assert.Equal(0, await service.DeleteAsync(found));
    }

    [Fact]
    public async Task Unreadable_settings_stop_a_cleanup()
    {
        var service = Create();
        await UsePool(service);
        File.WriteAllText(service.SettingsPath, "{ nope");

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => service.FindCleanupAsync(null, favorites: true));
    }
}
