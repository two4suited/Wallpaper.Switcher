using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public sealed class SettingsFormTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Accepts_the_defaults_and_an_existing_folder()
    {
        Assert.Null(SettingsForm.Problem(new Settings()));
        Assert.Null(SettingsForm.Problem(new Settings { PhotoFolder = _root }));
    }

    [Theory]
    [InlineData("bing", "", "relative/folder")]
    [InlineData("bing", "", "/no/such/folder/here")]
    [InlineData("nps", " ", "")]
    public void Explains_what_is_wrong(string source, string key, string folder) =>
        Assert.NotNull(SettingsForm.Problem(new Settings { Source = source, NpsApiKey = key, PhotoFolder = folder }));

    [Fact]
    public void Saves_only_what_was_changed_in_the_window()
    {
        var shown = new Settings();
        var current = shown with { Source = "commons" };

        var merged = SettingsForm.Merge(current, shown, shown with { NpsApiKey = " k " });

        Assert.Equal("commons", merged.Source);
        Assert.Equal("k", merged.NpsApiKey);
    }

    [Fact]
    public async Task Replacing_an_unreadable_file_keeps_a_copy()
    {
        var service = new WallpaperService(new HttpClient(), new FakeSetter(), [new FakeSource("pool", false, "a")], _root, _root);
        File.WriteAllText(service.SettingsPath, "{ nope");

        await service.UpdateSettingsAsync(s => s with { NpsApiKey = "k" });

        Assert.Equal("{ nope", File.ReadAllText(service.SettingsPath + ".bak"));
        Assert.Equal("k", Settings.Load(service.SettingsPath).NpsApiKey);
    }

    [Fact]
    public void Merging_takes_the_picture_size_only_if_it_was_changed()
    {
        var shown = new Settings();

        Assert.True(SettingsForm.Merge(shown, shown, shown with { FillScreen = true }).FillScreen);
        Assert.True(SettingsForm.Merge(shown with { FillScreen = true }, shown, shown).FillScreen);
    }

    [Fact]
    public void Merging_takes_a_picture_per_display_only_if_it_was_changed()
    {
        var shown = new Settings();

        Assert.True(SettingsForm.Merge(shown, shown, shown with { PicturePerDisplay = true }).PicturePerDisplay);
        Assert.True(SettingsForm.Merge(shown with { PicturePerDisplay = true }, shown, shown).PicturePerDisplay);
    }

    [Fact]
    public void Saving_the_window_keeps_the_choice_to_keep_the_picture()
    {
        var shown = new Settings();

        Assert.True(SettingsForm.Merge(shown with { KeepPicture = true }, shown, shown with { FillScreen = true }).KeepPicture);
    }

    [Fact]
    public void Merging_keeps_a_source_added_meanwhile()
    {
        var shown = new Settings { Source = "bing" };

        var merged = SettingsForm.Merge(shown with { Source = "bing,eso" }, shown, shown with { Source = "bing,nasa" });

        Assert.Equal("bing,eso,nasa", merged.Source);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bing,nps")]
    public void No_source_or_a_keyless_one_is_a_problem(string source) =>
        Assert.NotNull(SettingsForm.Problem(new Settings { Source = source }));
}
