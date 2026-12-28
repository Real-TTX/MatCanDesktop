using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MatCanDesktop.Core.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MatCanDesktop.Core.Editor;

/// <summary>
/// Where the browser in the window gets the pages of the editor from: an address on this computer that answers nobody who does not have the key the program makes at every start.
/// Below <c>/app</c> is the line between the page (<c>desktop.js</c>) and the program; what else there is, the two kinds decide: designs in files (<see cref="EditorService"/>) or on a server
/// (<see cref="Server.ServerEditor"/>). Each has a port of its own, so for the browser they are two sites that share nothing.
/// </summary>
public abstract class PageService : IAsyncDisposable
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions Orders = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    protected static readonly FileExtensionContentTypeProvider ContentTypes = new();
    private readonly string _cookie, _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly ConcurrentDictionary<Guid, Channel<(string Name, string Data)>> _lines = new();
    private readonly ConcurrentDictionary<string, PickedFile> _picked = new();
    private readonly CancellationTokenSource _ending = new();
    private WebApplication? _app;
    private string? _theme;
    /// <summary>Whether a page is open that has to save before it goes, and whether it has been asked to. The line to it may be gone for a moment: a browser drops every connection when the network of the computer changes.</summary>
    private volatile bool _hasPage, _isLeaving;

    /// <param name="cookie">Cookies belong to a computer, not to a port: each kind has its own.</param>
    protected PageService(string cookie, IEditorHost host) => (_cookie, Host) = (cookie, host);

    protected IEditorHost Host { get; }
    public int Port { get; private set; }
    protected string Origin => $"http://127.0.0.1:{Port}";

    /// <summary>Something nobody expected: for the log.</summary>
    public event Action<Exception>? Failed;

    protected void Fail(Exception exception) => Failed?.Invoke(exception);

    /// <param name="port">The one it had the last time: what the browser keeps of an unsaved design belongs to the address. 0 takes any.</param>
    public async Task StartAsync(int port)
    {
        try { await ListenAsync(port); }
        // Another program has it by now.
        catch (IOException) when (port != 0) { await ListenAsync(0); }
    }

    private async Task ListenAsync(int port)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, port);
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = 512L * 1024 * 1024;
        });
        builder.Services.AddRoutingCore();
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
        var app = builder.Build();
        app.Use(CheckAsync);
        app.UseRouting();
        MapProgram(app);
        Map(app);
        app.UseEndpoints(_ => { });
        try { await app.StartAsync(); }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
        _app = app;
        Port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
    }

    /// <summary>Everything outside <c>/app</c>.</summary>
    protected abstract void Map(WebApplication app);

    /// <summary>An address of this service with the key, so that only the program can open it.</summary>
    public Uri Enter(string path) => new($"{Origin}/app/enter?key={_key}&to={Uri.EscapeDataString(path)}");

    protected static string DesignerPath(long design, bool isDownload = false) => $"/Designs/{design}/Designer{(isDownload ? "?download=1" : "")}";

    /// <summary>"light", "dark" or null for the one of the system.</summary>
    public string? Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            Tell("theme", value ?? "");
        }
    }

    /// <summary>Asks the open page to save and to leave. <see cref="IEditorHost.Leave"/> or <see cref="IEditorHost.Stay"/> follows; false when no page is open.</summary>
    public bool AskToLeave()
    {
        if (!_hasPage) return false;
        _isLeaving = true;
        Tell("leave", "");
        return true;
    }

    /// <summary>Presses something of the open page: a button of its hidden head ("undo", "download" …) or an entry of its menu ("file:size", with an older page its place in the menu: "file:3").</summary>
    public void Press(string what) => Tell("press", what);

    /// <summary>Something of the row of options was pressed or has another value.</summary>
    /// <returns>False when no page is open.</returns>
    public bool Order(OptionOrder order)
    {
        if (!_hasPage) return false;
        Tell("option", Write(order));
        return true;
    }

    /// <summary>The same for the column at the left.</summary>
    public bool Order(SideOrder order)
    {
        if (!_hasPage) return false;
        Tell("side", Write(order));
        return true;
    }

    /// <summary>An order that counts as a press of a person in the page, as a script for the browser: a colour from the screen is only given to one.</summary>
    public static string AsPress(OptionOrder order) => $"window.DtHost.order({JsonSerializer.Serialize(Write(order))})";

    /// <summary>The same for the column at the left.</summary>
    public static string AsPress(SideOrder order) => $"window.DtHost.order({JsonSerializer.Serialize(Write(order))}, 'side')";

    private static string Write<T>(T order) => JsonSerializer.Serialize(order, Orders);

    /// <summary>Somebody has done something in the foot.</summary>
    /// <returns>False when there is no page that could hear it.</returns>
    public bool Order(FootOrder order)
    {
        if (!_hasPage) return false;
        Tell("foot", Write(order));
        return true;
    }

    /// <summary>Somebody has answered a dialog or chosen from a menu.</summary>
    /// <returns>False when there is no page that could hear it.</returns>
    public bool Order(DialogOrder order)
    {
        if (!_hasPage) return false;
        Tell("dialog", Write(order));
        return true;
    }

    /// <summary>Something above the sheets of a print was pressed.</summary>
    /// <returns>False when there is no page that could hear it.</returns>
    public bool Order(PrintOrder order)
    {
        if (!_hasPage) return false;
        Tell("print", Write(order));
        return true;
    }

    /// <summary>Files were dropped on the column or a dialog: the page takes them up as if they had been dropped on its own.</summary>
    public void Drop(IReadOnlyList<PickedFile> files)
    {
        if (_hasPage && files.Count > 0) Tell("files", JsonSerializer.Serialize(Keep(files), Json));
    }

    /// <summary>The row or the column needs a picture it cannot make: the letters of a font, an effect. <see cref="IEditorHost.Picture"/> follows, or nothing.</summary>
    public void AskForPicture(string name) => Tell("picture", name.ReplaceLineEndings(" "));

    /// <summary>Something of the window is open over the page: a press in the page closes it (<see cref="IEditorHost.Touch"/>). The window does not see what is pressed in there.</summary>
    public void WatchPresses() => Tell("watch", "");

    public void Rename(string name) => Tell("rename", name.ReplaceLineEndings(" "));

    private void Tell(string name, string data)
    {
        foreach (var line in _lines.Values) line.Writer.TryWrite((name, data));
    }

    // ---------------------------------------------------------------------------------------- who may ask

    private async Task CheckAsync(HttpContext http, RequestDelegate next)
    {
        SetHeaders(http.Response.Headers);
        // Another site's name for this computer (DNS rebinding), a page of another site or of the other service, another program: none of them has the key, or none is this page.
        var isOwn = http.Request.Host.Value == $"127.0.0.1:{Port}";
        var isEntering = http.Request.Path == "/app/enter" && Same(http.Request.Query["key"].ToString(), _key);
        var isForeign = http.Request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site";
        var isRead = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method);
        if (!isOwn || !isEntering && (isForeign || !Same(http.Request.Cookies[_cookie] ?? "", _key)) || !isRead && (http.Request.Headers.Origin != Origin || !IsGenuine(http.Request)))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        try { await next(http); }
        catch (Exception exception) when (!http.Response.HasStarted && exception is not OperationCanceledException)
        {
            var (status, message) = Explain(exception);
            if (status == StatusCodes.Status500InternalServerError) Fail(exception);
            http.Response.StatusCode = status;
            await http.Response.WriteAsJsonAsync(new { error = message, revision = (exception as MatCan.Logic.RevisionConflictException)?.CurrentRevision }, Json);
        }
    }

    protected virtual void SetHeaders(IHeaderDictionary headers)
    {
        headers.XContentTypeOptions = "nosniff";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
    }

    /// <summary>A request that changes something and comes from a page of this address: whether it carries what only the page knows.</summary>
    protected virtual bool IsGenuine(HttpRequest request) => true;

    protected virtual (int Status, string Message) Explain(Exception exception) => exception switch
    {
        MatCan.Logic.NotFoundException => (StatusCodes.Status404NotFound, exception.Message),
        MatCan.Logic.BizException => (StatusCodes.Status400BadRequest, exception.Message),
        JsonException or BadHttpRequestException or InvalidDataException => (StatusCodes.Status400BadRequest, T("Die Anfrage ist beschädigt.", "The request is damaged.")),
        _ => (StatusCodes.Status500InternalServerError, T("Das hat nicht geklappt.", "That did not work."))
    };

    protected static bool Same(string given, string wanted) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(wanted));

    // ---------------------------------------------------------------------------------------- answers

    protected static IResult Answer(object value) => Results.Json(value, Json);

    protected static async Task<T> BodyAsync<T>(HttpContext http) => await http.Request.ReadFromJsonAsync<T>(Json, http.RequestAborted) ?? throw new JsonException();

    protected static async Task<byte[]> BytesAsync(HttpContext http)
    {
        using var content = new MemoryStream();
        await http.Request.Body.CopyToAsync(content, http.RequestAborted);
        return content.ToArray();
    }

    protected static IResult Html(string page) => new NoStore(Results.Text(page, "text/html; charset=utf-8"));

    /// <summary>The program shows something else from here on; of the design nothing runs on.</summary>
    protected IResult Leave(EditorExit exit, long? design)
    {
        HasGone();
        Host.Leave(exit, design);
        return Empty();
    }

    /// <summary>Leaves with a sentence about what is wrong.</summary>
    protected IResult Lose(string message)
    {
        HasGone();
        Host.Lose(message);
        return Empty();
    }

    private void HasGone() => _hasPage = _isLeaving = false;

    private IResult Empty() => Html($"<!DOCTYPE html><html lang=\"{CoreLanguage.Name}\"{(_theme is "light" or "dark" ? $" data-theme=\"{_theme}\"" : "")}><head><meta charset=\"utf-8\"><meta name=\"color-scheme\" content=\"{_theme ?? "light dark"}\"><title>MatCan</title><link rel=\"stylesheet\" href=\"/app/desktop.css\"></head><body></body></html>");

    private sealed class NoStore(IResult page) : IResult
    {
        public Task ExecuteAsync(HttpContext http)
        {
            http.Response.Headers.CacheControl = "no-store";
            return page.ExecuteAsync(http);
        }
    }

    // ---------------------------------------------------------------------------------------- the line to the program

    private sealed record StateBody(long Design, string? Name, string? Save, bool CanUndo, bool CanRedo, IReadOnlyList<EditorCommand?>? File, IReadOnlyList<string>? Offers, string? People, int Editors);
    private sealed record StayBody(string? Save);
    private sealed record PickBody(string? Accept, bool Multiple);
    private sealed record ExportBody(long Design);
    private sealed record OpenBody(string? Address);

    /// <summary>The design as one file with everything in it.</summary>
    protected abstract Task<(string Name, byte[] Content)> ExportAsync(long design, CancellationToken cancellation);

    /// <summary>A link of the page that opens beside the editor, as the browser of the system can open it; null for one that leads nowhere outside.</summary>
    protected virtual Uri? OutsideOf(Uri link) => link.Authority != new Uri(Origin).Authority ? link : null;

    private void MapProgram(WebApplication app)
    {
        app.MapGet("/app/enter", (string to, HttpContext http) =>
        {
            // The program shows another page: whatever was open is over.
            HasGone();
            http.Response.Cookies.Append(_cookie, _key, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true });
            http.Response.Headers.CacheControl = "no-store";
            return to.StartsWith('/') && !to.StartsWith("//", StringComparison.Ordinal) ? Results.LocalRedirect(to) : Results.NotFound();
        });
        app.MapGet("/app/left", () => Leave(EditorExit.Left, null));
        app.MapGet("/app/desktop.js", (HttpContext http) => Own(http, "desktop.js", "text/javascript; charset=utf-8", text => text.Replace("{language}", CoreLanguage.Name, StringComparison.Ordinal).Replace("{locale}", CoreLanguage.Locale, StringComparison.Ordinal)));
        app.MapGet("/app/here.js", (HttpContext http) => Own(http, "here.js", "text/javascript; charset=utf-8"));
        app.MapGet("/app/desktop.css", (HttpContext http) => Own(http, "desktop.css", "text/css; charset=utf-8"));
        app.MapGet("/app/commands", async (HttpContext http) =>
        {
            http.Response.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-store";
            var line = Channel.CreateUnbounded<(string Name, string Data)>();
            var id = Guid.NewGuid();
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, _ending.Token);
            _lines[id] = line;
            _hasPage = true;
            // Asked while the line was gone.
            if (_isLeaving) line.Writer.TryWrite(("leave", ""));
            try
            {
                await http.Response.WriteAsync("retry: 500\n\n", ending.Token);
                await http.Response.Body.FlushAsync(ending.Token);
                await foreach (var (name, data) in line.Reader.ReadAllAsync(ending.Token))
                {
                    await http.Response.WriteAsync($"event: {name}\ndata: {data}\n\n", ending.Token);
                    await http.Response.Body.FlushAsync(ending.Token);
                }
            }
            catch (OperationCanceledException) { }
            finally { _lines.TryRemove(id, out _); }
        });
        app.MapPost("/app/state", async (HttpContext http) =>
        {
            var body = await BodyAsync<StateBody>(http);
            Host.Report(new EditorState(body.Design, body.Name ?? "", body.Save ?? "", body.CanUndo, body.CanRedo, body.File ?? [], body.Offers ?? [], body.People, body.Editors));
            return Results.NoContent();
        });
        app.MapPost("/app/options", async (HttpContext http) =>
        {
            Host.Describe(await BodyAsync<EditorOptions>(http));
            return Results.NoContent();
        });
        app.MapPost("/app/side", async (HttpContext http) =>
        {
            Host.Describe(await BodyAsync<EditorSide>(http));
            return Results.NoContent();
        });
        app.MapPost("/app/foot", async (HttpContext http) =>
        {
            Host.Describe(await BodyAsync<EditorFoot>(http));
            return Results.NoContent();
        });
        app.MapPost("/app/dialogs", async (HttpContext http) =>
        {
            Host.Describe(await BodyAsync<EditorDialogs>(http));
            return Results.NoContent();
        });
        app.MapPost("/app/print-view", async (HttpContext http) =>
        {
            Host.Describe(await BodyAsync<EditorPrint>(http));
            return Results.NoContent();
        });
        app.MapPost("/app/picture", async (string name, double scale, bool mask, HttpContext http) =>
        {
            Host.Picture(name, await BytesAsync(http), scale, mask);
            return Results.NoContent();
        });
        app.MapPost("/app/touch", () =>
        {
            Host.Touch();
            return Results.NoContent();
        });
        app.MapPost("/app/stay", async (HttpContext http) =>
        {
            _isLeaving = false;
            Host.Stay((await BodyAsync<StayBody>(http)).Save ?? "");
            return Results.NoContent();
        });
        app.MapPost("/app/open", async (HttpContext http) =>
        {
            if (Uri.TryCreate((await BodyAsync<OpenBody>(http)).Address, UriKind.Absolute, out var link) && link.Scheme is "https" or "http" && OutsideOf(link) is { } outside) Host.Open(outside);
            return Results.NoContent();
        });
        app.MapPost("/app/save", async (string name, HttpContext http) =>
        {
            await Host.SaveAsync(name, await BytesAsync(http));
            return Results.NoContent();
        });
        app.MapPost("/app/print", async (string name, HttpContext http) =>
        {
            await Host.PrintAsync(name, await BytesAsync(http));
            return Results.NoContent();
        });
        app.MapPost("/app/export", async (HttpContext http) =>
        {
            var (name, content) = await ExportAsync((await BodyAsync<ExportBody>(http)).Design, http.RequestAborted);
            await Host.SaveAsync(name, content);
            return Results.NoContent();
        });
        app.MapPost("/app/pick", async (HttpContext http) =>
        {
            var body = await BodyAsync<PickBody>(http);
            return Answer(Keep(await Host.PickAsync(body.Accept ?? "", body.Multiple)));
        });
        app.MapGet("/app/picked/{id}", (string id) => _picked.TryRemove(id, out var file) ? Results.Bytes(file.Content) : Results.NotFound());
    }

    /// <summary>Holds the files until the page has fetched them, each once.</summary>
    /// <returns>What the page has to know of them.</returns>
    private List<object> Keep(IReadOnlyList<PickedFile> files)
    {
        _picked.Clear();
        var kept = new List<object>();
        foreach (var file in files)
        {
            var id = Guid.NewGuid().ToString("N");
            _picked[id] = file;
            kept.Add(new { id, name = file.Name, type = ContentTypes.TryGetContentType(file.Name, out var type) ? type : "" });
        }
        return kept;
    }

    private static IResult Own(HttpContext http, string name, string type, Func<string, string>? fill = null)
    {
        http.Response.Headers.CacheControl = "no-cache";
        var text = Storage.WebContent.Text(name);
        return Results.Text(fill?.Invoke(text) ?? text, type);
    }

    public virtual async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _ending.CancelAsync();
        if (_app is not null) await _app.DisposeAsync();
        _ending.Dispose();
    }
}
