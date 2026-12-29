using Avalonia.Controls;

namespace MatCanDesktop.Browser;

/// <summary>WebKitGTK (the engine of GNOME Web) for the editor.</summary>
internal sealed class LinuxBrowser : IBrowser
{
    private readonly LinuxWebView _view = new();
    private string? _origin;

    public Control Control => _view;

    public async Task StartAsync(BrowserOptions options)
    {
        if (LinuxWebView.Missing is { } missing) throw new BrowserMissingException(missing);
        await _view.StartAsync(new LinuxWebOptions(Path.Combine(options.DataFolder, "browser")) { IsDeveloper = options.IsDeveloper, OpensOutside = OpensOutside });
    }

    private bool OpensOutside(Uri address)
    {
        if (address.Scheme is not ("https" or "http") || address.Authority == _origin) return false;
        Ui.Post(() => Ui.OpenExternal(address.AbsoluteUri));
        return true;
    }

    public void Navigate(Uri address)
    {
        _origin = address.Authority;
        _view.Navigate(address);
    }

    public void TakeFocus() => _view.TakeFocus();

    public void GiveFocus() => _view.GiveFocus();

    public void Press(string script) => Run(script);

    public void Run(string script) => _view.Run(script);
}
