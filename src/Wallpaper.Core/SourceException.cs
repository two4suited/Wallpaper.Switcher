namespace Wallpaper.Core;

/// <summary>A problem whose message is safe and useful to show the user.</summary>
public sealed class SourceException(string message) : Exception(message);
