using System.Net;
using System.Text;
using Avalonia.Controls;
using MatCanDesktop.Browser;

namespace MatCanDesktop.Tests;

/// <summary>Without a screen there is no native view: this one loads the page as a browser does, keeps its line to the program open and answers it, only without drawing anything.</summary>
internal sealed class FakeBrowser : IBrowser
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { CookieContainer = new CookieContainer() });
    private CancellationTokenSource _page = new();

    public static FakeBrowser? Last { get; private set; }
    /// <summary>What the page does when it is asked to leave.</summary>
    public Func<FakeBrowser, Task> OnLeave { get; set; } = browser => browser.GetAsync("/app/left");
    public Control Control { get; } = new Border();
    public Uri? Address { get; private set; }
    public string Html { get; private set; } = "";
    public bool IsListening { get; private set; }

    public Task StartAsync(BrowserOptions options)
    {
        Last = this;
        return Task.CompletedTask;
    }

    public void Navigate(Uri address)
    {
        IsListening = false;
        _ = Task.Run(() => LoadAsync(address));
    }

    public void TakeFocus() { }
    public void Run(string script) { }

    private async Task LoadAsync(Uri address)
    {
        await _page.CancelAsync();
        IsListening = false;
        var page = _page = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Get, address) { Headers = { { "Accept", "text/html" }, { "Sec-Fetch-Mode", "navigate" } } };
        using var answer = await _http.SendAsync(request);
        answer.EnsureSuccessStatusCode();
        var html = await answer.Content.ReadAsStringAsync();
        // Another page may have begun meanwhile. Where a design has been left there is nothing.
        if (page.IsCancellationRequested) return;
        (Address, Html) = (answer.RequestMessage!.RequestUri, html);
        if (!html.Contains("dt-ds", StringComparison.Ordinal)) return;
        try
        {
            using var line = new StreamReader(await _http.GetStreamAsync(new Uri(Address!, "/app/commands"), page.Token), Encoding.UTF8);
            IsListening = true;
            while (await line.ReadLineAsync(page.Token) is { } text)
                if (text == "event: leave") _ = AnswerAsync();
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or HttpRequestException) { }
    }

    /// <summary>What went wrong in the page.</summary>
    public Exception? Problem { get; private set; }

    private async Task AnswerAsync()
    {
        try { await OnLeave(this); }
        catch (Exception exception) { Problem = exception; }
    }

    /// <summary>A link of the page.</summary>
    public Task GetAsync(string path) => LoadAsync(new Uri(Address!, path));

    public async Task PostAsync(string path, HttpContent? content = null)
    {
        var token = System.Text.RegularExpressions.Regex.Match(Html, "name=\"dt-csrf\" content=\"([^\"]+)\"").Groups[1].Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Address!, path)) { Content = content ?? new StringContent("{}", Encoding.UTF8, "application/json"), Headers = { { "RequestVerificationToken", token }, { "Origin", Address!.GetLeftPart(UriPartial.Authority) } } };
        using var answer = await _http.SendAsync(request);
        answer.EnsureSuccessStatusCode();
    }
}
