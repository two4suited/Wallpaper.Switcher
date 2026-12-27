namespace Wallpaper.Core;

/// <summary>One entry of Bing's daily image feed.</summary>
public sealed record BingImage(string Date, string Title, string Copyright, Uri ImageUrl, Uri FallbackUrl, Uri? InfoUrl);
