#if WINDOWS
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using MatDesktop;
using Microsoft.Web.WebView2.Core;

namespace MatCanDesktop.Browser;

/// <summary>WebView2 (Edge's engine, a part of Windows 10 and 11) in a child window.</summary>
internal sealed class WebView2Browser : NativeControlHost, IBrowser
{
    private const int WsChild = 0x40000000, WsVisible = 0x10000000, WsClipChildren = 0x02000000;
    private readonly TaskCompletionSource<IntPtr> _window = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IntPtr _hwnd;
    private CoreWebView2Controller? _controller;
    private TopLevel? _topLevel;
    private string? _origin;

    public WebView2Browser() => SizeChanged += (_, _) => Fit();

    public Control Control => this;

    public async Task StartAsync(BrowserOptions options)
    {
        var hwnd = await _window.Task;
        try
        {
            Directory.CreateDirectory(options.DataFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, options.DataFolder, new CoreWebView2EnvironmentOptions { Language = Code });
            _controller = await environment.CreateCoreWebView2ControllerAsync(hwnd);
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or COMException or ArgumentException or InvalidOperationException)
        {
            throw new BrowserMissingException(exception.Message, exception);
        }
        var core = _controller.CoreWebView2;
        core.Settings.IsStatusBarEnabled = core.Settings.IsZoomControlEnabled = core.Settings.IsPasswordAutosaveEnabled = core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsReputationCheckingRequired = false;
        // F5, Ctrl+P and the like belong to the editor.
        core.Settings.AreBrowserAcceleratorKeysEnabled = core.Settings.AreDevToolsEnabled = options.IsDeveloper;
        core.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) && address.Authority == _origin) return;
            e.Cancel = true;
            if (address?.Scheme is "https" or "http") Ui.OpenExternal(address.ToString());
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) && address.Scheme is "https" or "http") Ui.OpenExternal(e.Uri);
        };
        core.ProcessFailed += (_, e) =>
        {
            // What was typed last waits in the browser's own store: the editor offers it.
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) core.Reload();
        };
        UseColours();
        ActualThemeVariantChanged += (_, _) => UseColours();
        Fit();
        _controller.IsVisible = IsEffectivelyVisible;
    }

    public void Navigate(Uri address)
    {
        _origin = address.Authority;
        _controller?.CoreWebView2.Navigate(address.AbsoluteUri);
    }

    public void TakeFocus() => _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);

    public void GiveFocus()
    {
        if (_topLevel?.TryGetPlatformHandle() is { } window) SetFocus(window.Handle);
    }

    public void Press(string script) => _ = _controller?.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", System.Text.Json.JsonSerializer.Serialize(new { expression = script, userGesture = true }));

    public void Run(string script) => _ = _controller?.CoreWebView2.ExecuteScriptAsync(script);

    /// <summary>Before a page has drawn anything it is as light or as dark as the window.</summary>
    private void UseColours()
    {
        if (_controller is null) return;
        var colour = MatTheme.ToColor(MatTheme.ColorOf("--mat-surface"));
        _controller.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, colour.R, colour.G, colour.B);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is Window window) window.PositionChanged += OnMoved;
        if (_topLevel is not null) _topLevel.ScalingChanged += OnScaled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is Window window) window.PositionChanged -= OnMoved;
        if (_topLevel is not null) _topLevel.ScalingChanged -= OnScaled;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && _controller is not null) _controller.IsVisible = IsVisible;
    }

    private void OnMoved(object? sender, PixelPointEventArgs e) => _controller?.NotifyParentWindowPositionChanged();
    private void OnScaled(object? sender, EventArgs e) => Fit();

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hwnd = CreateWindowEx(0, "Static", "", WsChild | WsVisible | WsClipChildren, 0, 0, 100, 100, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        _window.TrySetResult(_hwnd);
        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _controller?.Close();
        _controller = null;
        DestroyWindow(control.Handle);
        _hwnd = IntPtr.Zero;
    }

    private void Fit()
    {
        if (_controller is null || _hwnd == IntPtr.Zero) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        _controller.Bounds = new System.Drawing.Rectangle(0, 0, (int)Math.Round(Bounds.Width * scale), (int)Math.Round(Bounds.Height * scale));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);
}
#endif
