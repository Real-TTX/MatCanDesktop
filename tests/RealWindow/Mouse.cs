using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using static MatCanDesktop.Browser.ObjectiveC;

/// <summary>A mouse for one window: what the system would send to it, on the way it would come. Nobody else's pointer moves. Places are those of the window (the units of Avalonia).</summary>
internal static class Mouse
{
    public static Task DownAsync(TopLevel at, Point place) => SendAsync(at, place, 0);
    public static Task MoveAsync(TopLevel at, Point place, bool isDown) => SendAsync(at, place, isDown ? 1 : 2);
    public static Task UpAsync(TopLevel at, Point place) => SendAsync(at, place, 3);

    public static async Task PressAsync(TopLevel at, Point place)
    {
        await MoveAsync(at, place, isDown: false);
        await DownAsync(at, place);
        await UpAsync(at, place);
    }

#if WINDOWS
    private const int Move = 0x200, Down = 0x201, Up = 0x202;

    private static async Task SendAsync(TopLevel at, Point place, int what)
    {
        var (x, y) = ((int)Math.Round(place.X * at.RenderScaling), (int)Math.Round(place.Y * at.RenderScaling));
        PostMessage(at.TryGetPlatformHandle()!.Handle, what switch { 0 => Down, 3 => Up, _ => Move }, what is 0 or 1 ? 1 : 0, (y << 16) | (x & 0xFFFF));
        await Task.Delay(25);
    }

    /// <summary>As long as this is so the system gives the window every move of the pointer, also over the page, which has a window of its own.</summary>
    public static bool IsHeldBy(TopLevel at) => GetCapture() == at.TryGetPlatformHandle()!.Handle;

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, nint how, nint place);
    /// <summary>The window has them, not the page in it.</summary>
    public static bool HasKeys(TopLevel at) => GetFocus() == at.TryGetPlatformHandle()!.Handle;

    /// <summary>Keys for whoever has them: small letters, as the program gets them from the keyboard.</summary>
    public static async Task TypeAsync(TopLevel at, string text)
    {
        foreach (var letter in text)
        {
            var key = char.ToUpperInvariant(letter);
            var place = (nint)(MapVirtualKey(key, 0) << 16) | 1;
            PostMessage(GetFocus(), 0x100, key, place);
            PostMessage(GetFocus(), 0x101, key, place | unchecked((int)0xC0000000));
            await Task.Delay(30);
        }
        await Task.Delay(200);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint key, uint how);
#else
    private static async Task SendAsync(TopLevel at, Point place, int what)
    {
        if (OperatingSystem.IsLinux())
        {
            if (what is 1 or 2) await LinuxHand.MoveAsync(at, place);
            else await LinuxHand.PressAsync(isDown: what == 0);
            await Task.Delay(25);
            return;
        }
        var window = at.TryGetPlatformHandle()!.Handle;
        // From the bottom; the title bar of the system is part of the page of this window.
        var e = MouseEvent(Class("NSEvent"), Selector("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"), what switch { 0 => 1u, 1 => 6u, 2 => 5u, _ => 2u },
            place.X, at.ClientSize.Height - place.Y, 0, Environment.TickCount64 / 1000.0, Send(window, Selector("windowNumber")), IntPtr.Zero, 0, what is 2 ? 0 : 1, what is 0 or 1 ? 1f : 0f);
        PostEvent(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("postEvent:atStart:"), e, false);
        await Task.Delay(25);
    }

    /// <summary>AppKit gives every move to the view that was pressed. That it does is what the check sees.</summary>
    public static bool IsHeldBy(TopLevel at) => true;

    public static bool HasKeys(TopLevel at)
    {
        if (OperatingSystem.IsLinux()) return LinuxHand.HasKeys(at);
        var handle = (Avalonia.Platform.IMacOSTopLevelPlatformHandle)at.TryGetPlatformHandle()!;
        return Send(handle.NSWindow, Selector("firstResponder")) == handle.NSView;
    }

    public static Task TypeAsync(TopLevel at, string text) => OperatingSystem.IsLinux() ? LinuxHand.TypeAsync(text) : throw new NotSupportedException();

    private const string Library = "/usr/lib/libobjc.A.dylib";
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern IntPtr MouseEvent(IntPtr type, IntPtr selector, nuint kind, double x, double y, nuint flags, double time, IntPtr window, IntPtr context, nint number, nint clicks, float pressure);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern void PostEvent(IntPtr target, IntPtr selector, IntPtr e, [MarshalAs(UnmanagedType.I1)] bool isFirst);
#endif
}
