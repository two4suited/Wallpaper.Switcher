namespace Wallpaper.Core;

/// <summary>A photo a source offers. Id is unique within its source.</summary>
public sealed record Photo(string Id, string Title, string Credit, Uri ImageUrl, Uri? InfoUrl = null, Uri? FallbackUrl = null, string Description = "");
