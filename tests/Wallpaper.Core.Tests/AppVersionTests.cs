using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("2026.01.05+0123abc", "2026.01.05")]
    [InlineData("2026.01.05.2", "2026.01.05.2")]
    [InlineData(null, "0.0.0")]
    public void Shows_the_tag_date_without_the_commit(string? built, string shown) =>
        Assert.Equal(shown, AppVersion.Display(built));
}
