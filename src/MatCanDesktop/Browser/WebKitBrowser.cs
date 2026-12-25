using Avalonia.Controls;
using Avalonia.Platform;
using static MatCanDesktop.Browser.ObjectiveC;

namespace MatCanDesktop.Browser;

/// <summary>WKWebView (Safari's engine) as a native view, without a binding library. Files, printing and links that WebKit leaves to the program come from the page itself (desktop.js).</summary>
internal sealed class WebKitBrowser : NativeControlHost, IBrowser
{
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

    public void Run(string script)
    {
        if (_view != IntPtr.Zero) Send(_view, Selector("evaluateJavaScript:completionHandler:"), Text(script), IntPtr.Zero);
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        Load("/System/Library/Frameworks/WebKit.framework/WebKit");
        var configuration = Send(Send(Class("WKWebViewConfiguration"), Selector("alloc")), Selector("init"));
        _view = Send(Send(Class("WKWebView"), Selector("alloc")), Selector("initWithFrame:configuration:"), new Rectangle(0, 0, 800, 600), configuration);
        Send(configuration, Selector("release"));
        _isMade.TrySetResult();
        return new PlatformHandle(_view, "NSView");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Send(control.Handle, Selector("stopLoading"));
        Send(control.Handle, Selector("release"));
        _view = IntPtr.Zero;
    }
}
