using System.Text;
using Wallpaper.Core;

namespace Wallpaper.Core.Tests;

public class QuietTraceListenerTests
{
    [Fact]
    public void A_full_disk_does_not_throw()
    {
        var listener = new QuietTraceListener(new FullDisk());

        listener.WriteLine("x");
        listener.Flush();
    }

    private sealed class FullDisk : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => throw new IOException("No space left on device");

        public override void Flush() => throw new IOException("No space left on device");
    }
}
