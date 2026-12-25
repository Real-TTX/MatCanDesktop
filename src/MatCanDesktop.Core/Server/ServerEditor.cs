using System.Net;
using System.Text.RegularExpressions;
using MatCanDesktop.Core.Editor;
using MatCanDesktop.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace MatCanDesktop.Core.Server;

/// <summary>
/// The editor for the designs of a server. There is one editor, the page of the server; this stands between it and the browser in the window: it adds the cookie of this computer's session, which
/// the browser never sees, and answers what only the program can do (<c>/app</c>). Everything that is not the editor opens in the browser of the system, where the person is signed in themselves.
/// </summary>
public sealed partial class ServerEditor : PageService
{
    /// <summary>The server ends a session after a day.</summary>
    private static readonly TimeSpan SessionTime = TimeSpan.FromHours(12), PageTime = TimeSpan.FromSeconds(30);
    /// <summary>What belongs to one of the two connections and not to the message, and what the other side has no business with: cookies, keys, where the page was loaded from.</summary>
    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "Proxy-Connection", "TE", "Trailer", "Transfer-Encoding", "Upgrade", "Expect",
        "Host", "Cookie", "Set-Cookie", "Authorization", "Origin", "Referer", "Content-Length", "X-MatCan-Theme", "Strict-Transport-Security", "Alt-Svc", "Clear-Site-Data", "Server", "Date"
    };
    private readonly ServerClient _server;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _entering = new(1, 1);
    private Session? _session;

    public ServerEditor(ServerClient server, IEditorHost host, TimeProvider? time = null) : base("matcan-server", host)
    {
        (_server, _time) = (server, time ?? TimeProvider.System);
        _http = new HttpClient(ServerClient.NewHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>One sign-in of the window. Every request keeps the one it began with: a late answer about an old session cannot end the new one.</summary>
    /// <param name="Keys">The cookies the server let the window in with. It takes them back when the session is over; the answer itself does not always say so.</param>
    private sealed record Session(CookieContainer Cookies, IReadOnlyList<string> Keys, DateTimeOffset Began)
    {
        public bool IsOver(Uri address) => Keys.Any(key => Cookies.GetCookies(address)[key] is null);
    }

    /// <summary>Opens a design, once the server has let this computer in.</summary>
    public async Task<Uri> OpenAsync(long design, bool isDownload = false, CancellationToken cancellation = default)
    {
        await SessionAsync(cancellation);
        return Enter(DesignerPath(design, isDownload));
    }

    private async Task<Session> SessionAsync(CancellationToken cancellation) =>
        _session is { } session && _time.GetUtcNow() - session.Began < SessionTime ? session : await EnterAsync(_session, cancellation);

    /// <param name="seen">The session that was no good. Several requests notice it at the same moment; one of them gets the new one.</param>
    private async Task<Session> EnterAsync(Session? seen, CancellationToken cancellation)
    {
        await _entering.WaitAsync(cancellation);
        try
        {
            if (_session is { } there && there != seen) return there;
            var given = await _server.EnterAsync(cancellation);
            var cookies = new CookieContainer();
            // What the open page was given stays, or the server would not believe it any more.
            if (seen is not null) foreach (Cookie cookie in seen.Cookies.GetCookies(_server.Address)) if (!seen.Keys.Contains(cookie.Name)) cookies.Add(_server.Address, new Cookie(cookie.Name, cookie.Value, cookie.Path) { Secure = cookie.Secure, Expires = cookie.Expires });
            foreach (var cookie in given) cookies.SetCookies(_server.Address, cookie);
            return _session = new Session(cookies, [.. given.Select(cookie => cookie[..cookie.IndexOf('=')].Trim())], _time.GetUtcNow());
        }
        finally { _entering.Release(); }
    }

    protected override async Task<(string Name, byte[] Content)> ExportAsync(long design, CancellationToken cancellation)
    {
        var file = await _server.ExportAsync(design, cancellation);
        var package = MatCan.Core.Documents.DesignPackageFormat.Read(file).Package;
        return (MatCan.Core.Documents.DesignPackageFormat.FileName(package?.Name ?? "Design"), file);
    }

    protected override (int Status, string Message) Explain(Exception exception) => exception switch
    {
        ServerLostException => (StatusCodes.Status401Unauthorized, exception.Message),
        ServerAwayException => (StatusCodes.Status502BadGateway, exception.Message),
        _ => base.Explain(exception)
    };

    /// <summary>The page thinks it comes from here; for every other browser its links lead to the server.</summary>
    protected override Uri? OutsideOf(Uri link) => base.OutsideOf(link) ?? new Uri(_server.Address, link.PathAndQuery + link.Fragment);

    protected override void Map(WebApplication app) => app.Map("/{**path}", (RequestDelegate)PassAsync);

    // ---------------------------------------------------------------------------------------- between the browser and the server

    [GeneratedRegex(@"^/(Designs/\d+/Designer|Outputs/Run)$", RegexOptions.IgnoreCase)]
    private static partial Regex EditorPath();

    /// <summary>A page for the window, not something a page loads.</summary>
    private static bool IsPage(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && (request.Headers["Sec-Fetch-Mode"].ToString() is { Length: > 0 } mode ? mode == "navigate" : request.Headers.Accept.ToString().StartsWith("text/html", StringComparison.OrdinalIgnoreCase));

    private async Task PassAsync(HttpContext http)
    {
        var path = http.Request.Path;
        // A request that names a whole address instead of a path would change where the key goes.
        if (path.StartsWithSegments("/app") || !Target(http).StartsWith('/'))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var isPage = IsPage(http.Request);
        if (isPage && !EditorPath().IsMatch(path.Value!))
        {
            if (path != "/") Host.Open(new Uri(_server.Address, Target(http)));
            await Leave(path == "/" ? EditorExit.Start : EditorExit.Left, null).ExecuteAsync(http);
            return;
        }

        // Kept whole, because it may have to go a second time.
        var body = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) ? null : await BytesAsync(http);
        try
        {
            using var answer = await AskAsync(http, body, isPage);
            if (isPage && (int)answer.StatusCode >= 300)
            {
                // A page of the server that is none of the editor, or one that says what is wrong: the program says it in its own window.
                await Lose(answer.StatusCode switch
                {
                    // The server sends somebody without access to a page that says no more than this.
                    HttpStatusCode.NotFound or HttpStatusCode.Found or HttpStatusCode.SeeOther => T("Dieses Design gibt es auf dem Server nicht mehr, oder du darfst es nicht mehr öffnen.", "This design is no longer on the server, or you may no longer open it."),
                    HttpStatusCode.Forbidden => T("Dieses Design darfst du nicht öffnen.", "You may not open this design."),
                    _ => T($"Der Server hat einen Fehler gemeldet ({(int)answer.StatusCode}).", $"The server reported an error ({(int)answer.StatusCode}).")
                }).ExecuteAsync(http);
                return;
            }
            await GiveAsync(answer, http);
        }
        catch (Exception exception) when (isPage && exception is (ServerAwayException or ServerLostException or MatCan.Logic.BizException or MatCan.Logic.NotFoundException)) { await Lose(exception.Message).ExecuteAsync(http); }
        // To the page this is what it is: no connection. It keeps what was typed and tries again.
        catch (ServerAwayException) { http.Abort(); }
    }

    private static string Target(HttpContext http) => http.Features.Get<IHttpRequestFeature>()!.RawTarget;

    private async Task<HttpResponseMessage> AskAsync(HttpContext http, byte[]? body, bool isPage)
    {
        var session = await SessionAsync(http.RequestAborted);
        var answer = await SendAsync(http, body, isPage, session);
        if (!IsRefused(answer, session)) return answer;
        answer.Dispose();
        session = await EnterAsync(session, http.RequestAborted);
        answer = await SendAsync(http, body, isPage, session);
        if (!IsRefused(answer, session)) return answer;
        answer.Dispose();
        throw ServerClient.Lost();
    }

    /// <summary>The session is over: a page is led to the sign-in, some calls get a 401, and one that would work for a visitor too just loses its cookie.</summary>
    private bool IsRefused(HttpResponseMessage answer, Session session) => answer.StatusCode == HttpStatusCode.Unauthorized || session.IsOver(_server.Address)
        || (int)answer.StatusCode is >= 300 and < 400 && answer.Headers.Location is { } where && (where.IsAbsoluteUri ? where.AbsolutePath : where.OriginalString).StartsWith("/Account/Login", StringComparison.OrdinalIgnoreCase);

    private async Task<HttpResponseMessage> SendAsync(HttpContext http, byte[]? body, bool isPage, Session session)
    {
        using var request = new HttpRequestMessage(new HttpMethod(http.Request.Method), _server.Address.GetLeftPart(UriPartial.Authority) + Target(http));
        if (body is not null) request.Content = new ByteArrayContent(body);
        foreach (var (name, values) in http.Request.Headers)
            if (!Kept.Contains(name) && !request.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values)) request.Content?.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values);
        if (body is not null) request.Headers.TryAddWithoutValidation("Origin", _server.Address.GetLeftPart(UriPartial.Authority));
        if (session.Cookies.GetCookieHeader(_server.Address) is { Length: > 0 } cookies) request.Headers.TryAddWithoutValidation("Cookie", cookies);
        if (Theme is { } theme) request.Headers.TryAddWithoutValidation("X-MatCan-Theme", theme);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        // The assistant may think for minutes, a page does not.
        if (isPage) waiting.CancelAfter(PageTime);
        try
        {
            var answer = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, waiting.Token);
            if (answer.Headers.TryGetValues("Set-Cookie", out var given)) foreach (var cookie in given) session.Cookies.SetCookies(_server.Address, cookie);
            return answer;
        }
        catch (OperationCanceledException) when (!http.RequestAborted.IsCancellationRequested) { throw _server.Away(); }
        catch (Exception exception) when (exception is HttpRequestException or IOException) { throw _server.Away(exception); }
    }

    private async Task GiveAsync(HttpResponseMessage answer, HttpContext http)
    {
        http.Response.StatusCode = (int)answer.StatusCode;
        foreach (var (name, values) in answer.Headers.Concat(answer.Content.Headers))
            if (!Kept.Contains(name)) http.Response.Headers[name] = values.ToArray();
        if (answer.Headers.Location is { } where && where.IsAbsoluteUri && where.Authority == _server.Address.Authority) http.Response.Headers.Location = where.PathAndQuery;
        if (answer.Content.Headers.ContentLength is { } length) http.Response.ContentLength = length;
        if (HttpMethods.IsHead(http.Request.Method) || http.Response.StatusCode is StatusCodes.Status204NoContent or StatusCodes.Status304NotModified) return;
        try
        {
            await using var content = await answer.Content.ReadAsStreamAsync(http.RequestAborted);
            var piece = new byte[64 * 1024];
            // Piece by piece: the assistant writes while it thinks.
            while (await content.ReadAsync(piece, http.RequestAborted) is > 0 and var count)
            {
                await http.Response.Body.WriteAsync(piece.AsMemory(0, count), http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException) { http.Abort(); }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _http.Dispose();
        _entering.Dispose();
    }
}
