using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using MatCanDesktop.Browser;

namespace MatCanDesktop.Tests;

/// <summary>Without a screen there is no native view: this one loads the page as a browser does, keeps its line to the program open and answers it, only without drawing anything.</summary>
internal sealed class FakeBrowser : IBrowser
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { CookieContainer = new CookieContainer() });
    private CancellationTokenSource _page = new(), _line = new();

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

    /// <summary>The network of the computer has changed: a browser drops every connection and tries again half a second later.</summary>
    public void DropLine()
    {
        IsListening = false;
        _line.Cancel();
    }

    public void TakeFocus() { }
    public void GiveFocus() { }
    public void Run(string script) { }
    public void Press(string script) => Scripts.Add(script);

    /// <summary>What was to count as a press in the page.</summary>
    public List<string> Scripts { get; } = [];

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
        Pressed.Clear();
        Name = WebUtility.HtmlDecode(Regex.Match(html, "id=\"dt-name\"[^>]* value=\"([^\"]*)\"").Groups[1].Value);
        while (!page.IsCancellationRequested)
        {
            _line = CancellationTokenSource.CreateLinkedTokenSource(page.Token);
            await ListenAsync(_line.Token);
            if (!page.IsCancellationRequested) await Task.Delay(500);
        }
    }

    private async Task ListenAsync(CancellationToken ending)
    {
        try
        {
            using var line = new StreamReader(await _http.GetStreamAsync(new Uri(Address!, "/app/commands"), ending), Encoding.UTF8);
            IsListening = true;
            await ReportAsync();
            var command = "";
            while (await line.ReadLineAsync(ending) is { } text)
            {
                if (text.StartsWith("event: ", StringComparison.Ordinal)) command = text[7..];
                else if (text.StartsWith("data: ", StringComparison.Ordinal) || text == "data:")
                {
                    var data = text.Length > 6 ? text[6..] : "";
                    if (command == "leave") _ = AnswerAsync();
                    else if (command == "rename")
                    {
                        Name = data;
                        await ReportAsync();
                    }
                    else Pressed.Add(command == "press" ? data : command);
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or HttpRequestException) { }
    }

    /// <summary>What the title bar has pressed in the page: "undo", "file:size" …</summary>
    public List<string> Pressed { get; } = [];
    public string Name { get; private set; } = "";

    /// <summary>A server from before the contract: its menu has no ids and speaks only German.</summary>
    public bool IsOldPage { get; set; }

    /// <summary>What desktop.js tells the program about the page.</summary>
    public Task ReportAsync(string save = "saved", string? people = null, int editors = 0, params string[] offers) => PostAsync("/app/state", new StringContent(JsonSerializer.Serialize(new
    {
        design = long.Parse(Regex.Match(Html, "data-design-id=\"(\\d+)\"").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), name = Name, save, canUndo = save != "saved", canRedo = false,
        file = new object?[]
        {
            new { id = IsOldPage ? null : "new", label = "Neues Design …", icon = "file-plus", isDisabled = false }, new { id = IsOldPage ? null : "size", label = "Größe ändern …", icon = "scaling", isDisabled = save == "readonly" }, null,
            new { id = IsOldPage ? null : "stars", label = "Etwas Neues", icon = "star", isDisabled = false }
        }, offers, people, editors
    }), Encoding.UTF8, "application/json"));

    /// <summary>What went wrong in the page.</summary>
    public Exception? Problem { get; private set; }

    private async Task AnswerAsync()
    {
        try { await OnLeave(this); }
        catch (Exception exception) { Problem = exception; }
    }

    /// <summary>A file of the page.</summary>
    public Task<string> TextAsync(string path) => _http.GetStringAsync(new Uri(Address!, path));

    /// <summary>A link of the page.</summary>
    public Task GetAsync(string path) => LoadAsync(new Uri(Address!, path));

    public async Task PostAsync(string path, HttpContent? content = null)
    {
        var token = Regex.Match(Html, "name=\"dt-csrf\" content=\"([^\"]+)\"").Groups[1].Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Address!, path)) { Content = content ?? new StringContent("{}", Encoding.UTF8, "application/json"), Headers = { { "RequestVerificationToken", token }, { "Origin", Address!.GetLeftPart(UriPartial.Authority) } } };
        using var answer = await _http.SendAsync(request);
        answer.EnsureSuccessStatusCode();
    }
}
