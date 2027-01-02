using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Wallpaper.App.Platform;

/// <summary>Tells when a screen may be showing an old picture.</summary>
internal static class ScreenEvents
{
    /// <summary>
    /// Calls <paramref name="changed"/> when displays change and after sleep, and on macOS when another Space comes
    /// into view. It may be called several times for one change, and on any thread. Call this once.
    /// </summary>
    public static void Watch(Action changed)
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsScreenEvents.Watch(changed);
        }
        else if (OperatingSystem.IsMacOS())
        {
            MacScreenEvents.Watch(changed);
        }
    }
}

[SupportedOSPlatform("windows")]
internal static class WindowsScreenEvents
{
    public static void Watch(Action changed)
    {
        SystemEvents.DisplaySettingsChanged += (_, _) => changed();
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Resume)
            {
                changed();
            }
        };
    }
}

[SupportedOSPlatform("macos")]
internal static class MacScreenEvents
{
    private const string ObjC = "/usr/lib/libobjc.dylib";

    // Kept here so the delegate native code calls is never collected.
    private static readonly Handler Received = OnNotification;
    private static Action? _changed;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Handler(IntPtr self, IntPtr selector, IntPtr notification);

    public static void Watch(Action changed)
    {
        NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        _changed = changed;

        // Notifications are delivered to a method of an Objective-C object, so make a class with one.
        var type = objc_allocateClassPair(objc_getClass("NSObject"), "WallpaperScreenObserver", 0);
        var selector = sel_registerName("screensChanged:");
        if (type == IntPtr.Zero || !class_addMethod(type, selector, Marshal.GetFunctionPointerForDelegate(Received), "v@:@"))
        {
            throw new InvalidOperationException("Couldn't watch for screen changes.");
        }

        objc_registerClassPair(type);
        var observer = Send(Send(type, "alloc"), "init");

        var application = Send(objc_getClass("NSNotificationCenter"), "defaultCenter");
        var workspace = Send(Send(objc_getClass("NSWorkspace"), "sharedWorkspace"), "notificationCenter");
        Observe(application, observer, selector, "NSApplicationDidChangeScreenParametersNotification");
        Observe(workspace, observer, selector, "NSWorkspaceActiveSpaceDidChangeNotification");
        Observe(workspace, observer, selector, "NSWorkspaceDidWakeNotification");
    }

    private static void OnNotification(IntPtr self, IntPtr selector, IntPtr notification)
    {
        // An exception must not reach the native caller.
        try
        {
            _changed?.Invoke();
        }
        catch (Exception e)
        {
            Trace.TraceError(e.ToString());
        }
    }

    private static void Observe(IntPtr center, IntPtr observer, IntPtr selector, string name)
    {
        var text = objc_msgSend(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), name);
        objc_msgSend(center, sel_registerName("addObserver:selector:name:object:"), observer, selector, text, IntPtr.Zero);
    }

    private static IntPtr Send(IntPtr receiver, string message) => objc_msgSend(receiver, sel_registerName(message));

    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(ObjC)]
    private static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, nint extraBytes);

    [DllImport(ObjC)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool class_addMethod(IntPtr type, IntPtr selector, IntPtr implementation, string types);

    [DllImport(ObjC)]
    private static extern void objc_registerClassPair(IntPtr type);

    [DllImport(ObjC)]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC)]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, string argument);

    [DllImport(ObjC)]
    private static extern void objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr observer, IntPtr action, IntPtr name, IntPtr sender);
}
