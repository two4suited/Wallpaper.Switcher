using System.Diagnostics;

namespace Wallpaper.Core;

/// <summary>Writes traces to a log, and gives up silently if it can't, so logging never breaks the app.</summary>
public sealed class QuietTraceListener(TextWriter writer) : TextWriterTraceListener(writer)
{
    public override void Write(string? message) => Try(() => base.Write(message));

    public override void WriteLine(string? message) => Try(() => base.WriteLine(message));

    public override void Flush() => Try(base.Flush);

    private static void Try(Action write)
    {
        try
        {
            write();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
        }
    }
}
