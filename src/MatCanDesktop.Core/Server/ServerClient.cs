using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MatCan.Logic;

namespace MatCanDesktop.Core.Server;

/// <summary>No answer: the network, the certificate, a server that is off.</summary>
public sealed class ServerAwayException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Linux: the server was not even asked, because the key of this computer lies in a closed keyring.</summary>
    public bool IsKeyringLocked { get; init; }
}

/// <summary>The server does not know this computer any more: somebody disconnected it there, or changed the password.</summary>
public sealed class ServerLostException(string message) : Exception(message);

public sealed record ServerInfo(string Product, string Version, IReadOnlyList<string> Can, string AccountName, long MaxImportBytes);

/// <param name="Kind">"personal" or "team".</param>
public sealed record ServerPlace(long Id, string Kind, string Name, string? Color, bool CanCreate)
{
    public bool IsPersonal => Kind == "personal";
}

public sealed record FolderStep(long Id, string Name);

/// <param name="Way">From the top down to the folder itself.</param>
public sealed record ServerFolder(long Id, string Name, long SpaceId, IReadOnlyList<FolderStep> Way, bool CanCreate);

/// <param name="Picture">A word that changes with the preview; null without one.</param>
public sealed record ServerItem(string Kind, long Id, string Name, DateTimeOffset Changed, DateTimeOffset? Trashed, long SpaceId, string? SpaceName, string? Owner, string? Color, double? Width, double? Height, string? Unit, string? Picture, bool CanEdit, bool CanManage)
{
    public bool IsFolder => Kind == "folder";
}

public sealed record ServerList(ServerFolder? Folder, IReadOnlyList<ServerItem> Items, int Total);

/// <summary>What to list. <paramref name="Scope"/>: "space", "shared", "recent" or "trash".</summary>
public sealed record ServerQuery(string Scope, long? Space = null, long? Folder = null, string Search = "", bool ByName = false, int Offset = 0, int Limit = 60);

public sealed record ServerDesign(long Id, string Name);

/// <summary>The interface of a MatCan server for programs (docs/APPS-API.md there), with the key of this computer.</summary>
public sealed class ServerClient : IDisposable
{
    public const string Root = "/api/apps/v1";
    /// <summary>Under this name the server knows the program.</summary>
    public const string ClientId = "matcan-desktop";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan CallTime = TimeSpan.FromSeconds(30), FileTime = TimeSpan.FromMinutes(5);
    private readonly HttpClient _http;
    private readonly Func<string?> _read;
    private readonly Func<bool>? _isLocked;
    private readonly SemaphoreSlim _reading = new(1, 1);
    private string? _key;

    /// <param name="key">Read when it is needed first: on a Mac that asks the keychain.</param>
    /// <param name="isLocked">Linux: whether a key that does not come only lies in a closed keyring. Then every call tries again.</param>
    public ServerClient(Uri address, Func<string?> key, Func<bool>? isLocked = null)
    {
        Address = address;
        (_read, _isLocked) = (key, isLocked);
        _http = new HttpClient(NewHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public Uri Address { get; }

    /// <summary>For every call to a server: no detours to other addresses, and it notices soon that nobody is there.</summary>
    internal static SocketsHttpHandler NewHandler() => new() { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(5), ActivityHeadersPropagator = null };

    public Task<ServerInfo> InfoAsync(CancellationToken cancellation = default) => ReadAsync<ServerInfo>(HttpMethod.Get, "/capabilities", cancellation);

    public async Task<IReadOnlyList<ServerPlace>> PlacesAsync(CancellationToken cancellation = default) => (await ReadAsync<PlacesAnswer>(HttpMethod.Get, "/places", cancellation)).Places;

    public Task<ServerList> ListAsync(ServerQuery query, CancellationToken cancellation = default) =>
        ReadAsync<ServerList>(HttpMethod.Get, "/designs" + Words(("scope", query.Scope), ("spaceId", query.Space), ("folderId", query.Folder), ("q", query.Search), ("sort", query.ByName ? "name" : "updated"), ("offset", query.Offset), ("limit", query.Limit)), cancellation);

    /// <summary>What has no value is left out: an empty one is no number to the server.</summary>
    private static string Words(params (string Name, object? Value)[] words) =>
        "?" + string.Join('&', words.Select(word => (word.Name, Text: Convert.ToString(word.Value, CultureInfo.InvariantCulture))).Where(word => !string.IsNullOrEmpty(word.Text)).Select(word => $"{word.Name}={Uri.EscapeDataString(word.Text!)}"));

    /// <summary>Null when the design has none.</summary>
    public async Task<byte[]?> PictureAsync(long design, CancellationToken cancellation = default)
    {
        try
        {
            using var answer = await SendAsync(HttpMethod.Get, $"/designs/{design}/picture", null, CallTime, cancellation);
            return await answer.Content.ReadAsByteArrayAsync(cancellation);
        }
        catch (NotFoundException) { return null; }
    }

    public Task<ServerDesign> CreateAsync(string? format, double? width, double? height, string? unit, string name, long? space, long? folder, CancellationToken cancellation = default) =>
        ReadAsync<ServerDesign>(HttpMethod.Post, "/designs", cancellation, new { format, width, height, unit, name, spaceId = space, folderId = folder });

    /// <summary>Takes a design file in, with its pictures and fonts.</summary>
    /// <param name="picture">The preview (PNG); without one the design has none until somebody changes it.</param>
    public async Task<ServerDesign> ImportAsync(byte[] file, long? space, long? folder, byte[]? picture = null, CancellationToken cancellation = default)
    {
        ServerDesign design;
        using (var answer = await SendAsync(HttpMethod.Post, "/designs/import" + Words(("spaceId", space), ("folderId", folder)), () => new ByteArrayContent(file) { Headers = { ContentType = new("application/json") } }, FileTime, cancellation))
            design = await ReadAsync<ServerDesign>(answer, cancellation);
        // The design is there; a preview that does not arrive is no reason to say it is not.
        if (picture is not null)
            try { (await SendAsync(HttpMethod.Post, $"/designs/{design.Id}/picture", () => new ByteArrayContent(picture) { Headers = { ContentType = new("image/png") } }, CallTime, cancellation)).Dispose(); }
            catch (Exception exception) when (exception is ServerAwayException or ServerLostException or BizException or NotFoundException) { }
        return design;
    }

    public async Task<byte[]> ExportAsync(long design, CancellationToken cancellation = default)
    {
        using var answer = await SendAsync(HttpMethod.Get, $"/designs/{design}/export", null, FileTime, cancellation);
        return await answer.Content.ReadAsByteArrayAsync(cancellation);
    }

    public Task RenameAsync(long design, string name, CancellationToken cancellation = default) => ReadAsync<ServerDesign>(HttpMethod.Post, $"/designs/{design}/rename", cancellation, new { name });
    public Task<ServerDesign> DuplicateAsync(long design, CancellationToken cancellation = default) => ReadAsync<ServerDesign>(HttpMethod.Post, $"/designs/{design}/duplicate", cancellation, new { });
    public Task TrashAsync(IEnumerable<long> designs, CancellationToken cancellation = default) => DoAsync("/designs/trash", new { ids = designs }, cancellation);
    public Task RestoreAsync(IEnumerable<long> designs, CancellationToken cancellation = default) => DoAsync("/designs/restore", new { ids = designs }, cancellation);

    /// <summary>The server forgets this computer.</summary>
    public Task SignOutAsync(CancellationToken cancellation = default) => DoAsync("/device/logout", new { }, cancellation);

    /// <summary>Asks for a session of the window; its cookie stays with <paramref name="browser"/>.</summary>
    /// <returns>The cookies of the session, as the server sends them.</returns>
    internal async Task<IReadOnlyList<string>> EnterAsync(CancellationToken cancellation)
    {
        using var answer = await SendAsync(HttpMethod.Post, "/browser", null, CallTime, cancellation);
        return answer.Headers.TryGetValues("Set-Cookie", out var cookies) ? [.. cookies] : throw NoMatCan();
    }

    private sealed record PlacesAnswer(IReadOnlyList<ServerPlace> Places);
    private sealed record ProblemAnswer(string? Message);

    private async Task DoAsync(string path, object body, CancellationToken cancellation)
    {
        using var answer = await SendAsync(HttpMethod.Post, path, () => JsonContent.Create(body, options: Json), CallTime, cancellation);
    }

    private async Task<T> ReadAsync<T>(HttpMethod method, string path, CancellationToken cancellation, object? body = null)
    {
        using var answer = await SendAsync(method, path, body is null ? null : () => JsonContent.Create(body, options: Json), CallTime, cancellation);
        return await ReadAsync<T>(answer, cancellation);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage answer, CancellationToken cancellation)
    {
        try { return await answer.Content.ReadFromJsonAsync<T>(Json, cancellation) ?? throw new JsonException(); }
        catch (JsonException) { throw NoMatCan(); }
    }

    /// <summary>Told after every call whether the server is there and knows this computer. Any thread.</summary>
    internal Action<ServerReach>? Reached { get; set; }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Func<HttpContent>? content, TimeSpan time, CancellationToken cancellation)
    {
        try
        {
            var answer = await AskAsync(method, path, content, time, cancellation);
            Reached?.Invoke(ServerReach.There);
            return answer;
        }
        catch (Exception exception) when (exception is ServerAwayException or ServerLostException)
        {
            Reached?.Invoke(exception is ServerLostException ? ServerReach.Lost : exception is ServerAwayException { IsKeyringLocked: true } ? ServerReach.Locked : ServerReach.Away);
            throw;
        }
    }

    /// <summary>Beside the window: on Linux the desktop may ask for the password of its keyring meanwhile.</summary>
    private async Task<string> KeyAsync(CancellationToken cancellation)
    {
        if (_key is { } known) return known;
        await _reading.WaitAsync(cancellation);
        try
        {
            if (_key is null && await Task.Run(_read, cancellation).WaitAsync(cancellation) is { Length: > 0 } key) _key = key;
            if (_key is { } found) return found;
            throw _isLocked?.Invoke() == true
                ? new ServerAwayException(T("Starte MatCan neu und gib das Kennwort des Schlüsselbunds ein.", "Restart MatCan and enter the password of the keyring.")) { IsKeyringLocked = true }
                : (Exception)Lost();
        }
        finally { _reading.Release(); }
    }

    private async Task<HttpResponseMessage> AskAsync(HttpMethod method, string path, Func<HttpContent>? content, TimeSpan time, CancellationToken cancellation)
    {
        var key = await KeyAsync(cancellation);
        using var request = new HttpRequestMessage(method, new Uri(Address, Root + path)) { Content = content?.Invoke() };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        ending.CancelAfter(time);
        HttpResponseMessage answer;
        try { answer = await _http.SendAsync(request, ending.Token); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw Away(); }
        catch (Exception exception) when (exception is HttpRequestException or IOException) { throw Away(exception); }
        if (answer.IsSuccessStatusCode) return answer;
        using (answer)
        {
            string? message = null;
            if (answer.Content.Headers.ContentType?.MediaType == "application/json")
            {
                try { message = (await answer.Content.ReadFromJsonAsync<ProblemAnswer>(Json, cancellation))?.Message; }
                catch (JsonException) { }
            }
            throw answer.StatusCode switch
            {
                HttpStatusCode.Unauthorized => Lost(),
                HttpStatusCode.NotFound => message is null ? NoMatCan() : new NotFoundException(message),
                HttpStatusCode.Forbidden or HttpStatusCode.BadRequest when message is not null => new BizException(message),
                HttpStatusCode.RequestEntityTooLarge => new BizException(T("Das Design ist für den Server zu groß.", "The design is too big for the server.")),
                HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => Away(),
                < HttpStatusCode.BadRequest => NoMatCan(),
                _ => new BizException(T($"Der Server hat einen Fehler gemeldet ({(int)answer.StatusCode}).", $"The server reported an error ({(int)answer.StatusCode})."))
            };
        }
    }

    internal ServerAwayException Away(Exception? inner = null) => new(T($"{ServerAddress.NameOf(Address)} ist gerade nicht erreichbar.", $"{ServerAddress.NameOf(Address)} cannot be reached right now."), inner);
    internal static ServerLostException Lost() => new(T("Der Server kennt diesen Computer nicht mehr. Verbinde ihn neu.", "The server no longer knows this computer. Connect it again."));
    private static BizException NoMatCan() => new(T("Unter dieser Adresse antwortet kein MatCan, das mit diesem Programm arbeitet.", "No MatCan that works with this program answers at this address."));

    public void Dispose() => _http.Dispose();
}
