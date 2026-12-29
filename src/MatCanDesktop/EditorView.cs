using Avalonia.Controls;
using MatCanDesktop.Browser;
using MatDesktop;

namespace MatCanDesktop;

/// <summary>The editor of MatCan in the browser of the system. It is made with the first design and stays.</summary>
internal sealed class EditorView(string dataFolder) : Panel
{
    private IBrowser? _browser;

    /// <summary>The keys belong to the design again, after something of the window was pressed.</summary>
    public void TakeFocus() => _browser?.TakeFocus();

    /// <summary>The keys belong to the window: something of it has opened.</summary>
    public void GiveFocus() => _browser?.GiveFocus();

    /// <summary>A script the page takes for the press of a person.</summary>
    public void Press(string script) => _browser?.Press(script);

    public async Task OpenAsync(Uri address)
    {
        Children.RemoveAll(Children.OfType<MatEmptyState>().ToList());
        if (_browser is null)
        {
            IBrowser? browser = null;
            try
            {
                browser = Browsers.Make();
                Children.Add(browser.Control);
                await browser.StartAsync(new BrowserOptions(dataFolder, App.Channel == "local"));
                _browser = browser;
            }
            catch (BrowserMissingException)
            {
                if (browser is not null) Children.Remove(browser.Control);
                if (OperatingSystem.IsLinux())
                    Children.Add(new MatEmptyState("globe", T("Ein Baustein von Linux fehlt", "A part of Linux is missing"), T("Installiere WebKitGTK 4.1 (Debian und Ubuntu: libwebkit2gtk-4.1-0) und öffne das Design noch einmal.", "Install WebKitGTK 4.1 (Debian and Ubuntu: libwebkit2gtk-4.1-0) and open the design again."), null));
                else
                    Children.Add(new MatEmptyState("globe", T("Ein Baustein von Windows fehlt", "A part of Windows is missing"), T("Der Editor braucht „Microsoft Edge WebView2“. Installiere es und öffne das Design noch einmal.", "The editor needs “Microsoft Edge WebView2”. Install it and open the design again."),
                    Ui.Button("download", T("WebView2 holen", "Get WebView2"), () => Ui.OpenExternal("https://go.microsoft.com/fwlink/p/?LinkId=2124703"), isPrimary: true)));
                return;
            }
        }
        _browser.Navigate(address);
        _browser.TakeFocus();
    }
}
