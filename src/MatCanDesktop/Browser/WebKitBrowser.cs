using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using static MatCanDesktop.Browser.ObjectiveC;

namespace MatCanDesktop.Browser;

/// <summary>WKWebView (Safari's engine) as a native view, without a binding library. Files, printing and links that WebKit leaves to the program come from the page itself (desktop.js).</summary>
internal sealed class WebKitBrowser : NativeControlHost, IBrowser
{
    private static IntPtr _frameType;
    private readonly TaskCompletionSource _isMade = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IntPtr _view;

    public Control Control => this;

    public async Task StartAsync(BrowserOptions options)
    {
        await _isMade.Task;
        // From macOS 13.3 on Safari's inspector opens only what allows it.
        if (options.IsDeveloper && SendBool(_view, Selector("respondsToSelector:"), Selector("setInspectable:"))) SendVoid(_view, Selector("setInspectable:"), true);
    }

    public void Navigate(Uri address)
    {
        if (_view == IntPtr.Zero) return;
        var url = Send(Class("NSURL"), Selector("URLWithString:"), Text(address.AbsoluteUri));
        Send(_view, Selector("loadRequest:"), Send(Class("NSURLRequest"), Selector("requestWithURL:"), url));
    }

    public void TakeFocus()
    {
        var window = _view == IntPtr.Zero ? IntPtr.Zero : Send(_view, Selector("window"));
        if (window != IntPtr.Zero) Send(window, Selector("makeFirstResponder:"), _view);
    }

    public void GiveFocus()
    {
        var window = _view == IntPtr.Zero ? IntPtr.Zero : Send(_view, Selector("window"));
        if (window != IntPtr.Zero && TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle handle) Send(window, Selector("makeFirstResponder:"), handle.NSView);
    }

    public void Press(string script) => Run(script);

    public void Run(string script)
    {
        if (_view != IntPtr.Zero) Send(_view, Selector("evaluateJavaScript:completionHandler:"), Text(script), IntPtr.Zero);
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        Load("/System/Library/Frameworks/WebKit.framework/WebKit");
        var configuration = Send(Send(Class("WKWebViewConfiguration"), Selector("alloc")), Selector("init"));
        var size = new Rectangle(0, 0, 800, 600);
        _view = Send(Send(Class("WKWebView"), Selector("alloc")), Selector("initWithFrame:configuration:"), size, configuration);
        Send(configuration, Selector("release"));
        var frame = Send(Send(FrameType(), Selector("alloc")), Selector("initWithFrame:"), size);
        const int GrowsWithIt = 2 | 16; // NSViewWidthSizable, NSViewHeightSizable
        Send(_view, Selector("setAutoresizingMask:"), GrowsWithIt);
        Send(frame, Selector("addSubview:"), _view);
        _isMade.TrySetResult();
        return new PlatformHandle(frame, "NSView");
    }

    /// <summary>The view between the browser and the window. Without it no key with ⌘ that the page leaves alone reaches the menu bar, so ⌘C and ⌘V do nothing in a text field.</summary>
    /// <remarks>WebKit offers the command of a key to the views above it, and sends the key on only when none takes it. The view of Avalonia takes every command and does nothing with it, so that of a key with ⌘ goes around it.
    /// A key that nobody wants comes back and ends here: the window would beep.</remarks>
    private static unsafe IntPtr FrameType()
    {
        if (_frameType != IntPtr.Zero) return _frameType;
        var type = NewClass(Class("NSView"), "MatCanBrowserFrame", 0);
        AddMethod(type, Selector("doCommandBySelector:"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&OnCommand, "v@::");
        AddMethod(type, Selector("keyDown:"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&OnKey, "v@:@");
        Register(type);
        return _frameType = type;
    }

    /// <summary>"noop:" is the command of a key with ⌘ that means nothing in a text. All others end here: the window knows some of them itself, that of Escape for one.</summary>
    [UnmanagedCallersOnly]
    private static void OnCommand(IntPtr self, IntPtr command, IntPtr wanted)
    {
        if (wanted == Selector("noop:")) Send(Send(self, Selector("window")), command, wanted);
    }

    [UnmanagedCallersOnly]
    private static void OnKey(IntPtr self, IntPtr command, IntPtr key) { }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Send(_view, Selector("stopLoading"));
        Send(_view, Selector("removeFromSuperview"));
        Send(_view, Selector("release"));
        Send(control.Handle, Selector("release"));
        _view = IntPtr.Zero;
    }
}
