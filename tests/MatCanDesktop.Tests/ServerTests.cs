using System.Collections.Concurrent;
using System.Net;
using System.Text;
using MatCan.Logic;
using MatCanDesktop.Core.Editor;
using MatCanDesktop.Core.Infrastructure;
using MatCanDesktop.Core.Server;
using MatDesktop;
using Xunit;

namespace MatCanDesktop.Tests;

/// <summary>The connection to a server and what stands between its editor and the window.</summary>
[Collection("language")]
public sealed class ServerTests
{
    public ServerTests() => CoreLanguage.IsGerman = true;

    internal static async Task<TestApp> ConnectedAsync(FakeServer server)
    {
        var app = new TestApp();
        Assert.True(await app.Core.ConnectAsync(server.Address.ToString(), _ => { }, new Progress<MatDeviceStart>(), default));
        return app;
    }

    [Fact]
    public async Task Connects_once_the_person_has_allowed_it_and_leaves_nothing_behind()
    {
        await using var server = new FakeServer { IsAllowed = null };
        await using var app = new TestApp();
        var opened = "";
        var connecting = app.Core.ConnectAsync($"{server.Address}Designs/7/Designer", page => opened = page, new Progress<MatDeviceStart>(), default);
        await Task.Delay(300);
        Assert.False(connecting.IsCompleted);
        server.IsAllowed = true;
        Assert.True(await connecting);
        Assert.StartsWith(server.Address.ToString(), opened);
        Assert.Equal(("Anna Beispiel", 1), (app.Core.Server!.Account, server.Connected));

        // the key is in no file anybody can read, and the settings know only where the server is
        var data = app.Folder("data");
        foreach (var file in Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Where(_ => OperatingSystem.IsWindows()))
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            Assert.DoesNotContain("mdk_", await reader.ReadToEndAsync());
        }

        await app.Core.DisconnectAsync();
        Assert.Equal((null, 0), (app.Core.Server, server.Connected));
        Assert.Null(app.Core.Settings.Read().Server);
    }

    [Fact]
    public async Task Says_what_is_wrong_when_it_cannot_connect()
    {
        await using var server = new FakeServer { IsAllowed = false };
        await using var app = new TestApp();
        async Task<string> TryAsync(string address) => (await Assert.ThrowsAsync<BizException>(() => app.Core.ConnectAsync(address, _ => { }, new Progress<MatDeviceStart>(), default))).Message;
        Assert.Contains("abgelehnt", await TryAsync(server.Address.ToString()));
        Assert.Contains("nicht erreichbar", await TryAsync("http://127.0.0.1:9"));
        Assert.Contains("https", await TryAsync("http://matcan.example.com"));
        Assert.Contains("Adresse", await TryAsync(" "));

        server.IsAllowed = null;
        using var cancelling = new CancellationTokenSource(200);
        Assert.False(await app.Core.ConnectAsync(server.Address.ToString(), _ => { }, new Progress<MatDeviceStart>(), cancelling.Token));
        Assert.Null(app.Core.Server);
    }

    [Fact]
    public async Task Only_the_own_network_goes_without_https()
    {
        foreach (var (typed, is_) in new[] { ("matcan.example.com", "https://matcan.example.com/"), ("https://matcan.example.com/Designs/7", "https://matcan.example.com/"), ("http://192.168.1.20:3043", "http://192.168.1.20:3043/"), ("http://nas.local", "http://nas.local/"), ("http://localhost:3043/x", "http://localhost:3043/") })
            Assert.Equal(is_, ServerAddress.Parse(typed).ToString());
        foreach (var typed in new[] { "http://8.8.8.8", "http://matcan.example.com", "ftp://nas", "file:///c:/x", "http://172.32.0.1", "" }) Assert.Throws<BizException>(() => ServerAddress.Parse(typed));
        await Task.CompletedTask;
    }

    /// <summary>What the browser of the window does: it keeps the cookies it is given and says which page asks.</summary>
    private sealed class Window : IDisposable
    {
        private readonly CookieContainer _cookies = new();
        private readonly HttpClient _http;

        public Window() => _http = new HttpClient(new SocketsHttpHandler { CookieContainer = _cookies });
        public Uri? Page { get; private set; }
        public IEnumerable<string> Cookies => _cookies.GetAllCookies().Select(cookie => cookie.Name);

        public async Task<string> OpenAsync(Uri address)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address) { Headers = { { "Accept", "text/html" } } };
            using var answer = await _http.SendAsync(request);
            Page = answer.RequestMessage!.RequestUri;
            Assert.False(answer.Headers.Contains("Set-Cookie") && answer.Headers.GetValues("Set-Cookie").Any(cookie => cookie.StartsWith(".MatCan", StringComparison.Ordinal)));
            return await answer.Content.ReadAsStringAsync();
        }

        public Task<HttpResponseMessage> SaveAsync(string document, string? origin = null) =>
            _http.SendAsync(new HttpRequestMessage(HttpMethod.Post, new Uri(Page!, "/api/designs/1")) { Content = new StringContent(document, Encoding.UTF8, "application/json"), Headers = { { "Origin", origin ?? Page!.GetLeftPart(UriPartial.Authority) }, { "RequestVerificationToken", "token" } } });

        public Task<HttpResponseMessage> GetAsync(string path, HttpCompletionOption option = HttpCompletionOption.ResponseContentRead) => _http.GetAsync(new Uri(Page!, path), option);
        public void Dispose() => _http.Dispose();
    }

    [Fact]
    public async Task The_window_gets_the_editor_and_never_a_key()
    {
        await using var server = new FakeServer();
        await using var app = await ConnectedAsync(server);
        var host = new Host();
        using var window = new Window();
        var (_, address) = await app.Core.Server!.OpenAsync(1, false, host);
        Assert.Contains("Speisekarte", await window.OpenAsync(address));
        Assert.Equal(["matcan-server"], window.Cookies);

        using (var saved = await window.SaveAsync("{\"a\":1}")) Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(server.Seen.TryDequeue(out var seen));
        Assert.Equal("{\"a\":1}", seen.Body);
        Assert.Equal(server.Address.GetLeftPart(UriPartial.Authority), seen.Headers["Origin"]);
        Assert.DoesNotContain("Authorization", seen.Headers.Keys);
        Assert.DoesNotContain("matcan-server", seen.Headers["Cookie"]);

        // somebody without the key of the window, and another page
        using var stranger = new HttpClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(new Uri(window.Page!, "/Designs/1/Designer"))).StatusCode);
        using (var foreign = await window.SaveAsync("{}", "http://evil.example")) Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Empty(server.Seen);
    }

    [Fact]
    public async Task A_session_that_has_ended_is_renewed_once_and_nothing_is_lost()
    {
        await using var server = new FakeServer();
        await using var app = await ConnectedAsync(server);
        using var window = new Window();
        await window.OpenAsync((await app.Core.Server!.OpenAsync(1, false, new Host())).Address);
        Assert.Equal(1, server.Entered);
        for (var round = 2; round <= 4; round++)
        {
            server.EndSessions();
            var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => window.SaveAsync("{\"b\":2}")));
            Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
            Assert.Equal(round, server.Entered);
        }
        // and a session the server would soon end by itself is not waited for
        app.Time.Ahead = TimeSpan.FromHours(13);
        using (var saved = await window.SaveAsync("{}")) Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(5, server.Entered);
    }

    [Fact]
    public async Task Away_is_no_connection_and_disconnected_is_said()
    {
        await using var server = new FakeServer();
        await using var app = await ConnectedAsync(server);
        var host = new Host();
        using var window = new Window();
        var connection = app.Core.Server!;
        await window.OpenAsync((await connection.OpenAsync(1, false, host)).Address);

        // The page takes no answer for "offline", keeps what was typed and tries again.
        server.IsAway = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => window.SaveAsync("{}"));
        await Assert.ThrowsAsync<ServerAwayException>(() => connection.Client.PlacesAsync());
        await window.OpenAsync(new Uri(window.Page!, "/Designs/1/Designer"));
        Assert.Contains("nicht erreichbar", host.Said("lost"));
        server.IsAway = false;
        await window.OpenAsync((await connection.OpenAsync(1, false, host)).Address);
        using (var saved = await window.SaveAsync("{}")) Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // gone, or not for this person
        await window.OpenAsync((await connection.OpenAsync(99, false, host)).Address);
        Assert.Contains("gibt es auf dem Server nicht mehr", host.Said("lost"));

        await window.OpenAsync((await connection.OpenAsync(1, false, host)).Address);
        server.Disconnect();
        using (var refused = await window.SaveAsync("{}"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Contains("Verbinde ihn neu", System.Text.Json.JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
        }
        await Assert.ThrowsAsync<ServerLostException>(() => connection.Client.PlacesAsync());
    }

    [Fact]
    public async Task What_is_no_editor_opens_elsewhere_and_answers_come_as_they_are_written()
    {
        await using var server = new FakeServer();
        await using var app = await ConnectedAsync(server);
        var host = new Host();
        using var window = new Window();
        await window.OpenAsync((await app.Core.Server!.OpenAsync(1, false, host)).Address);

        using (var answer = await window.GetAsync("/api/ai/words", HttpCompletionOption.ResponseHeadersRead))
        {
            using var words = new StreamReader(await answer.Content.ReadAsStreamAsync());
            Assert.Equal("data: eins", await words.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            server.MayGoOn.SetResult();
            Assert.EndsWith("data: zwei\n\n", await words.ReadToEndAsync());
        }

        var editor = window.Page!;
        await window.OpenAsync(new Uri(editor, "/Designs/Edit/1?tab=history"));
        Assert.Equal(new Uri(server.Address, "/Designs/Edit/1?tab=history").ToString(), host.Said("open"));
        Assert.Equal("Left", host.Said("leave"));
        await window.OpenAsync(new Uri(editor, "/"));
        Assert.Equal("Start", host.Said("leave"));
    }

    [Fact]
    public async Task What_the_browser_keeps_belongs_to_one_account()
    {
        await using var server = new FakeServer();
        await using var app = await ConnectedAsync(server);
        async Task<int> PortAsync() => (await app.Core.Server!.OpenAsync(1, false, new Host())).Address.Port;
        var port = await PortAsync();
        async Task AgainAsync() => Assert.True(await app.Core.ConnectAsync(server.Address.ToString(), _ => { }, new Progress<MatDeviceStart>(), default));

        await AgainAsync();
        Assert.Equal(port, await PortAsync());
        server.Account = "Ben Muster";
        await AgainAsync();
        Assert.NotEqual(port, await PortAsync());
    }

    private sealed class Host : IEditorHost
    {
        private readonly ConcurrentQueue<(string What, string Text)> _said = new();
        /// <summary>The last of its kind; everything before is forgotten.</summary>
        public string Said(string what)
        {
            var text = _said.LastOrDefault(said => said.What == what).Text;
            Assert.NotNull(text);
            if (what != "open") _said.Clear();
            return text;
        }

        public void Leave(EditorExit exit, long? design) => _said.Enqueue(("leave", exit.ToString()));
        public void Lose(string message) => _said.Enqueue(("lost", message));
        public void Open(Uri address) => _said.Enqueue(("open", address.ToString()));
        public void Stay(string save) { }
        public void Report(EditorState state) { }
        public void Describe(EditorOptions options) { }
        public void Describe(EditorSide side) { }
        public void Describe(EditorFoot foot) { }
        public void Describe(EditorDialogs dialogs) { }
        public void Describe(EditorPrint print) { }
        public void Picture(string name, byte[] png, double scale, bool isMask) { }
        public void Touch() { }
        public Task SaveAsync(string name, byte[] content) => Task.CompletedTask;
        public Task<IReadOnlyList<PickedFile>> PickAsync(string accept, bool isMultiple) => Task.FromResult<IReadOnlyList<PickedFile>>([]);
        public Task PrintAsync(string name, byte[] pdf) => Task.CompletedTask;
    }
}
