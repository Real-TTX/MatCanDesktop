using Avalonia.Controls;

namespace MatCanDesktop.Browser;

/// <param name="Origin">The only address that opens in here; every other one goes to the browser of the system.</param>
/// <param name="IsDeveloper">Shows the tools for developers.</param>
internal sealed record BrowserOptions(string DataFolder, Uri Origin, bool IsDeveloper);

/// <summary>The browser of the system in a control: WebView2 (Windows), WKWebView (macOS). It shows the editor.</summary>
internal interface IBrowser
{
    Control Control { get; }

    /// <summary>Throws a <see cref="BrowserMissingException"/> when the system has none.</summary>
    Task StartAsync(BrowserOptions options);

    void Navigate(Uri address);

    /// <summary>The keys go to the page.</summary>
    void TakeFocus();

    /// <summary>A script in the page, for tests/RealWindow: it works in the editor like a person.</summary>
    void Run(string script);
}

internal sealed class BrowserMissingException(string message, Exception? inner = null) : Exception(message, inner);

internal static class Browsers
{
    /// <summary>Tests give their own: without a screen there is no native view.</summary>
    public static Func<IBrowser> Make { get; set; } = () =>
#if WINDOWS
        new WebView2Browser();
#else
        OperatingSystem.IsMacOS() ? new WebKitBrowser() : throw new BrowserMissingException("MatCan runs on Windows and macOS.");
#endif
}
