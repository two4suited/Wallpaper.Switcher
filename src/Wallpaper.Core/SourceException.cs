using System.Net;

namespace Wallpaper.Core;

/// <summary>A problem whose message is safe and useful to show the user.</summary>
public sealed class SourceException(string message) : Exception(message)
{
    /// <summary>True when the service itself is down or busy, so trying later may work.</summary>
    public bool Temporary { get; private init; }

    public static SourceException Answered(string name, HttpStatusCode status) =>
        new($"{name} answered {(int)status}.") { Temporary = (int)status >= 500 || status == HttpStatusCode.TooManyRequests };
}
