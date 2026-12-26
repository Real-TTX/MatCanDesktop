using System.Runtime.InteropServices;
using Avalonia.Controls;
using static MatCanDesktop.Browser.ObjectiveC;

/// <summary>Keys on a Mac. They go into the own program only, the way the system would send them.</summary>
internal static class Hand
{
    [Flags]
    public enum With { Nothing = 0, Command = 1, Shift = 2 }

    private const nuint KeyDown = 10, KeyUp = 11, ShiftFlag = 1 << 17, CommandFlag = 1 << 20;
    private static IntPtr _pretended, _sendEvent;

    private static IntPtr Application => Send(Class("NSApplication"), Selector("sharedApplication"));

    /// <summary>True when a window of the program gets the keys. Behind a locked screen there is none.</summary>
    public static bool HasKeys => Send(Application, Selector("keyWindow")) != IntPtr.Zero;

    /// <param name="key">A letter, or "enter", "escape".</param>
    public static async Task KeyAsync(string key, With with = With.Nothing)
    {
        var (code, text) = key switch { "enter" => ((ushort)36, "\r"), "escape" => ((ushort)53, "\u001b"), _ => (CodeOf(key), key) };
        var plain = with.HasFlag(With.Shift) ? text.ToUpperInvariant() : text;
        var flags = (with.HasFlag(With.Command) ? CommandFlag : 0) | (with.HasFlag(With.Shift) ? ShiftFlag : 0);
        var number = Send(Send(Application, Selector("keyWindow")), Selector("windowNumber"));
        foreach (var kind in new[] { KeyDown, KeyUp })
        {
            var e = KeyEvent(Class("NSEvent"), Selector("keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"), kind, 0, 0, flags, Environment.TickCount64 / 1000.0, number, IntPtr.Zero, Text(text), Text(plain), false, code);
            // Into the queue, where those of the keyboard arrive: macOS ends a step of undo only when it takes the next event out of there.
            PostEvent(Application, Selector("postEvent:atStart:"), e, false);
        }
        // Long enough for a second time that must not come.
        await Task.Delay(400);
    }

    /// <summary>Where a letter is on the keyboard of this computer: the menu bar goes by that, and on a German one Z is not where it is on others.</summary>
    private static ushort CodeOf(string letter)
    {
        for (ushort code = 0; code < 50; code++)
        {
            var press = CGEventCreateKeyboardEvent(IntPtr.Zero, code, true);
            var found = Marshal.PtrToStringUTF8(Send(Send(Send(Class("NSEvent"), Selector("eventWithCGEvent:"), press), Selector("charactersIgnoringModifiers")), Selector("UTF8String")));
            CFRelease(press);
            if (found == letter) return code;
        }
        throw new ArgumentException(letter);
    }

    /// <summary>Behind a locked screen no window is the active one, and only that one has a menu bar and the keys. So the window says that it is, to itself, to WebKit and to Avalonia.</summary>
    public static unsafe void Pretend(Window window)
    {
        _pretended = window.TryGetPlatformHandle()!.Handle;
        var (own, application) = (object_getClass(_pretended), object_getClass(Application));
        delegate* unmanaged<IntPtr, IntPtr, byte> yes = &Yes;
        delegate* unmanaged<IntPtr, IntPtr, IntPtr> pretended = &Pretended;
        delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> sendEvent = &SendEvent;
        _sendEvent = Method(application, Selector("sendEvent:"));
        class_replaceMethod(application, Selector("sendEvent:"), (IntPtr)sendEvent, "v@:@");
        class_replaceMethod(own, Selector("isKeyWindow"), (IntPtr)yes, "c@:");
        class_replaceMethod(own, Selector("isMainWindow"), (IntPtr)yes, "c@:");
        class_replaceMethod(application, Selector("isActive"), (IntPtr)yes, "c@:");
        class_replaceMethod(application, Selector("keyWindow"), (IntPtr)pretended, "@@:");
        class_replaceMethod(application, Selector("mainWindow"), (IntPtr)pretended, "@@:");
        Send(_pretended, Selector("becomeKeyWindow"));
        Send(Send(Class("NSNotificationCenter"), Selector("defaultCenter")), Selector("postNotificationName:object:"), Text("NSWindowDidBecomeKeyNotification"), _pretended);
    }

    /// <summary>What the system does with a key while the window is the active one: with ⌘ first to the views, then to the menu bar; what neither wants, and every other key, to the view that has the keys.</summary>
    /// <remarks>WebKit sends a key the page does not want through here a second time and then lets it pass.</remarks>
    [UnmanagedCallersOnly]
    private static unsafe void SendEvent(IntPtr self, IntPtr command, IntPtr e)
    {
        var kind = Number(e, Selector("type"));
        if (kind is not (KeyDown or KeyUp))
        {
            ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)_sendEvent)(self, command, e);
            return;
        }
        var isCommand = kind == KeyDown && (Number(e, Selector("modifierFlags")) & CommandFlag) != 0;
        if (isCommand && (SendBool(_pretended, Selector("performKeyEquivalent:"), e) || SendBool(Send(self, Selector("mainMenu")), Selector("performKeyEquivalent:"), e))) return;
        Send(_pretended, Selector("sendEvent:"), e);
    }

    [UnmanagedCallersOnly] private static byte Yes(IntPtr self, IntPtr command) => 1;
    [UnmanagedCallersOnly] private static IntPtr Pretended(IntPtr self, IntPtr command) => _pretended;

    private const string Library = "/usr/lib/libobjc.A.dylib";
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern IntPtr KeyEvent(IntPtr type, IntPtr selector, nuint kind, double x, double y, nuint flags, double time, IntPtr window, IntPtr context, IntPtr characters, IntPtr plain, [MarshalAs(UnmanagedType.I1)] bool isRepeat, ushort code);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern void PostEvent(IntPtr target, IntPtr selector, IntPtr e, [MarshalAs(UnmanagedType.I1)] bool isFirst);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern nuint Number(IntPtr target, IntPtr selector);
    [DllImport(Library, EntryPoint = "class_getMethodImplementation")] private static extern IntPtr Method(IntPtr type, IntPtr selector);
    [DllImport(Library)] private static extern IntPtr class_replaceMethod(IntPtr type, IntPtr selector, IntPtr function, string types);
    [DllImport(Library)] private static extern IntPtr object_getClass(IntPtr thing);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort code, [MarshalAs(UnmanagedType.I1)] bool isDown);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static extern void CFRelease(IntPtr thing);
}
