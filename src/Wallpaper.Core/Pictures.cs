namespace Wallpaper.Core;

/// <summary>Picture files that cleaning up would delete.</summary>
public sealed record Cleanup(IReadOnlyList<string> Files, long Bytes)
{
    public static Cleanup None { get; } = new([], 0);
}
