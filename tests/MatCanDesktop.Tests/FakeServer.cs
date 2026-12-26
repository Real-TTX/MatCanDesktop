using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using MatCan.Core.Documents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatCanDesktop.Tests;

/// <summary>As much of a MatCan server as the program sees of it (docs/APPS-API.md there); tests/e2e/server.mjs runs against a real one.</summary>
internal sealed class FakeServer : IAsyncDisposable
{
    internal sealed record Design(long Id, string Name, long Space, long? Folder, string? Owner = null)
    {
        public string Name { get; set; } = Name;
        public DateTimeOffset Changed { get; set; } = DateTimeOffset.UtcNow.AddMinutes(-Id);
        public DateTimeOffset? Trashed { get; set; }
        public byte[]? Picture { get; set; }
        public string? File { get; set; }
    }

    private static readonly byte[] Pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, bool> _sessions = new();
    private readonly HashSet<string> _keys = [];
    private long _next = 1000;

    public FakeServer()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRoutingCore();
        _app = builder.Build();
        _app.Use(async (http, next) =>
        {
            if (IsAway) http.Abort();
            else await next(http);
        });
        _app.UseRouting();
        MapSignIn();
        MapDesigns();
        MapEditor();
        _app.UseEndpoints(_ => { });
        _app.StartAsync().GetAwaiter().GetResult();
        Address = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        Designs = [new(1, "Speisekarte", 10, null), new(2, "Visitenkarte Anna", 10, null), new(3, "Plakat Sommerfest", 10, 50), new(4, "Aushang", 20, null, "Ben Muster"), new(5, "Einladung", 30, null, "Clara Muster")];
        Designs[1].Picture = Pixel;
    }

    public Uri Address { get; }
    public string Account { get; set; } = "Anna Beispiel";
    /// <summary>What the person says in the browser: null while they think.</summary>
    public bool? IsAllowed { get; set; } = true;
    public bool IsAway { get; set; }
    public List<Design> Designs { get; }
    public Dictionary<long, string> Folders { get; } = new() { [50] = "Feste" };
    /// <summary>How often the window was let in.</summary>
    public int Entered { get; private set; }
    /// <summary>What the calls behind the window looked like when they arrived here.</summary>
    public ConcurrentQueue<(string Path, Dictionary<string, string> Headers, string Body)> Seen { get; } = new();
    public TaskCompletionSource MayGoOn { get; } = new();

    public void EndSessions() => _sessions.Clear();

    public void Disconnect()
    {
        lock (_keys) _keys.Clear();
        EndSessions();
    }

    public int Connected { get { lock (_keys) return _keys.Count; } }

    private void MapSignIn()
    {
        _app.MapPost("/api/apps/v1/device/start", () => Results.Json(new { deviceCode = "wait", userCode = "WXYZ-1234", verificationUrl = new Uri(Address, "/Account/Devices?code=WXYZ-1234").ToString(), interval = 1, expiresIn = 600 }));
        _app.MapPost("/api/apps/v1/device/poll", () =>
        {
            if (IsAllowed is not { } isAllowed) return Results.Json(new { code = "authorization_pending" }, statusCode: 202);
            if (!isAllowed) return Results.Json(new { code = "access_denied" }, statusCode: 403);
            var key = "mdk_" + Guid.NewGuid().ToString("N");
            lock (_keys) _keys.Add(key);
            return Results.Json(new { token = key, accountName = Account, email = "admin@example.com" });
        });
    }

    private bool Knows(HttpContext http) { lock (_keys) return http.Request.Headers.Authorization.ToString() is { Length: > 7 } word && _keys.Contains(word[7..]); }

    private void MapDesigns()
    {
        var api = _app.MapGroup("/api/apps/v1").AddEndpointFilter(async (call, next) => Knows(call.HttpContext) ? await next(call) : Results.StatusCode(401));
        api.MapPost("/device/logout", (HttpContext http) =>
        {
            lock (_keys) _keys.Remove(http.Request.Headers.Authorization.ToString()[7..]);
            return Results.NoContent();
        });
        api.MapGet("/capabilities", () => Results.Json(new { product = "MatCan", version = "1.0", can = new[] { "designs" }, accountName = Account, maxImportBytes = 1000000 }));
        api.MapGet("/places", () => Results.Json(new { places = new object[] { new { id = 10, kind = "personal", name = "Meine Projekte", canCreate = true }, new { id = 20, kind = "team", name = "Verein", color = "#0a7590", canCreate = true }, new { id = 21, kind = "team", name = "Vorstand", canCreate = false } } }));
        api.MapGet("/designs", (string? scope, long? spaceId, long? folderId, string? q, string? sort, int? offset, int? limit) =>
        {
            IEnumerable<Design> found = Designs.Where(design => design.Trashed is not null == (scope == "trash"));
            found = scope switch { "space" => found.Where(design => design.Space == (spaceId ?? 10) && (q is not null || design.Folder == folderId)), "shared" => found.Where(design => design.Space == 30), _ => found };
            if (q is not null) found = found.Where(design => design.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
            List<object> all = [.. scope == "space" && spaceId == 10 && folderId is null && q is null ? Folders.Select(folder => Row("folder", folder.Key, folder.Value, DateTimeOffset.UtcNow, null, 10, null, null, true)) : [],
                .. (sort == "name" ? found.OrderBy(design => design.Name) : found.OrderByDescending(design => design.Changed)).Select(design => Row("design", design.Id, design.Name, design.Changed, design.Trashed, design.Space, design.Owner, design.Picture is null ? null : $"abc{design.Id}", design.Space != 30))];
            return Results.Json(new
            {
                folder = folderId is { } id && Folders.TryGetValue(id, out var name) ? new { id, name, spaceId = 10, way = new[] { new { id, name } }, canCreate = true } : null,
                items = all.Skip(offset ?? 0).Take(limit ?? 60), total = all.Count
            });
        });
        api.MapGet("/designs/{id:long}/picture", (long id) => Find(id)?.Picture is { } picture ? Results.Bytes(picture, "image/png") : Results.NotFound());
        api.MapPost("/designs/{id:long}/picture", async (long id, HttpContext http) =>
        {
            Find(id)!.Picture = await BytesAsync(http);
            return Results.NoContent();
        });
        api.MapPost("/designs", (JsonElement body) => Made(new Design(_next++, body.GetProperty("name").GetString()!, Space(body.TryGetProperty("spaceId", out var space) ? space : default), null)));
        api.MapPost("/designs/import", async (long? spaceId, long? folderId, HttpContext http) =>
        {
            var file = await BytesAsync(http);
            return DesignPackageFormat.Read(file).Package is { } package ? Made(new Design(_next++, package.Name, spaceId ?? 10, folderId) { File = Encoding.UTF8.GetString(file) }) : Results.Json(new { message = "Das ist keine gültige Design-Datei." }, statusCode: 400);
        });
        api.MapGet("/designs/{id:long}/export", (long id) => Results.Text(Find(id)!.File ?? Empty(Find(id)!.Name), "application/json"));
        api.MapPost("/designs/{id:long}/rename", (long id, JsonElement body) =>
        {
            var design = Find(id)!;
            design.Name = body.GetProperty("name").GetString()!;
            return Results.Json(new { id, name = design.Name });
        });
        api.MapPost("/designs/{id:long}/duplicate", (long id) => Made(Find(id)! with { Id = _next++, Name = Find(id)!.Name + " (Kopie)" }));
        api.MapPost("/designs/trash", (JsonElement body) => Trash(body, DateTimeOffset.UtcNow));
        api.MapPost("/designs/restore", (JsonElement body) => Trash(body, null));
        api.MapPost("/browser", (HttpContext http) =>
        {
            var session = Guid.NewGuid().ToString("N");
            _sessions[session] = true;
            Entered++;
            http.Response.Headers.SetCookie = $".MatCan={session}; path=/; httponly; samesite=lax";
            return Results.NoContent();
        });
    }

    private void MapEditor()
    {
        bool IsIn(HttpContext http)
        {
            if (http.Request.Cookies[".MatCan"] is { } session && _sessions.ContainsKey(session)) return true;
            http.Response.Headers.SetCookie = ".MatCan=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/";
            return false;
        }
        _app.MapGet("/Designs/{id:long}/Designer", (long id, HttpContext http) =>
        {
            if (!IsIn(http)) return Results.Redirect("/Account/Login?ReturnUrl=x");
            if (Find(id) is not { } design) return Results.Redirect("/Share/NoAccess");
            http.Response.Headers.Append("Set-Cookie", "antiforgery=paper; path=/; httponly");
            return Results.Text($"<!DOCTYPE html><html data-origin=\"{Address.GetLeftPart(UriPartial.Authority)}\"><head><meta name=\"dt-csrf\" content=\"token\"></head><body><div id=\"dt-ds\" data-design-id=\"{design.Id}\"><input id=\"dt-name\" value=\"{design.Name}\" /></div></body></html>", "text/html");
        });
        // As at the real one: a visitor may have a link for the design, so what a session that has ended gets is "the token is wrong", not "sign in".
        _app.MapPost("/api/designs/{id:long}", async (long id, HttpContext http) =>
        {
            Seen.Enqueue((http.Request.Path, http.Request.Headers.ToDictionary(header => header.Key, header => header.Value.ToString(), StringComparer.OrdinalIgnoreCase), Encoding.UTF8.GetString(await BytesAsync(http))));
            return IsIn(http) && http.Request.Cookies["antiforgery"] == "paper" ? Results.Json(new { id, revision = 2 }) : Results.Json(new { error = "Die Sitzung ist abgelaufen." }, statusCode: 400);
        });
        _app.MapGet("/api/ai/words", async (HttpContext http) =>
        {
            http.Response.ContentType = "text/event-stream";
            await http.Response.WriteAsync("data: eins\n\n");
            await http.Response.Body.FlushAsync();
            await MayGoOn.Task;
            await http.Response.WriteAsync("data: zwei\n\n");
        });
    }

    private static object Row(string kind, long id, string name, DateTimeOffset changed, DateTimeOffset? trashed, long space, string? owner, string? picture, bool isOwn) =>
        new { kind, id, name, changed, trashed, spaceId = space, spaceName = (string?)null, owner, color = (string?)null, width = 85.0, height = 55.0, unit = "mm", picture, canEdit = isOwn, canManage = isOwn };

    private Design? Find(long id) => Designs.Find(design => design.Id == id);
    private static long Space(JsonElement space) => space.ValueKind == JsonValueKind.Number ? space.GetInt64() : 10;
    public static string Empty(string name) => Encoding.UTF8.GetString(DesignPackageFormat.Write(new DesignPackage(name, null, null, FakeDocument, [], [])));
    public static string FakeDocument { get; set; } = "{}";

    private IResult Made(Design design)
    {
        lock (Designs) Designs.Add(design);
        design.Changed = DateTimeOffset.UtcNow;
        return Results.Json(new { id = design.Id, name = design.Name }, statusCode: 201);
    }

    private IResult Trash(JsonElement body, DateTimeOffset? when)
    {
        foreach (var id in body.GetProperty("ids").EnumerateArray()) Find(id.GetInt64())!.Trashed = when;
        return Results.NoContent();
    }

    private static async Task<byte[]> BytesAsync(HttpContext http)
    {
        using var content = new MemoryStream();
        await http.Request.Body.CopyToAsync(content);
        return content.ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        MayGoOn.TrySetResult();
        await _app.StopAsync(new CancellationToken(true));
        await _app.DisposeAsync();
    }
}
