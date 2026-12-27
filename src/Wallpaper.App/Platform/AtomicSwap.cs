using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Wallpaper.App.Platform;

/// <summary>Exchanges two files or folders in one step, so there is never a moment with nothing at either path.</summary>
[SupportedOSPlatform("macos")]
internal static class AtomicSwap
{
    private const uint Swap = 0x00000002;

    public static void Exchange(string first, string second)
    {
        if (RenameExclusive(first, second, Swap) != 0)
        {
            throw new IOException("Couldn't swap the app.", new Win32Exception(Marshal.GetLastPInvokeError()));
        }
    }

    [DllImport("libc", EntryPoint = "renamex_np", SetLastError = true)]
    private static extern int RenameExclusive(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);
}
