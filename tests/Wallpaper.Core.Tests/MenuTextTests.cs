using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public class MenuTextTests
{
    [Fact]
    public void Wraps_and_shortens()
    {
        Assert.Equal(["one two", "three\u2026"], MenuText.Wrap("one two three four", width: 7, maxLines: 2));
        Assert.Empty(MenuText.Wrap("  "));
    }

    [Fact]
    public void Reads_a_jpeg_size()
    {
        var path = Path.GetTempFileName();
        File.WriteAllBytes(path, [0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xC0, 0, 8, 8, 0x04, 0x38, 0x07, 0x80]);

        Assert.Equal((1920, 1080), ImageSize.Read(path));

        File.Delete(path);
    }
}
