using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MatCan.Core.Documents;
using MatCan.Core.Output;
using MatCan.Logic;
using MatCanDesktop.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MatCanDesktop.Core.Editor;

/// <summary>
/// The server side of MatCan's editor for one person on their own computer: the same addresses, answered from files. It listens on this computer only, and answers nobody who does not
/// have the key the program makes at every start.
/// </summary>
public sealed class EditorService : IAsyncDisposable
{
    private const string Cookie = "matcan-desktop";
    private const string Immutable = "private, max-age=31536000, immutable", Revalidate = "private, no-cache";
    private const string ContentRules = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self' blob: data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();
    private readonly WebContent _web;
    private readonly EditorPages _pages;
    private readonly IEditorHost _host;
    private readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private readonly ConcurrentDictionary<Guid, Channel<(string Name, string Data)>> _lines = new();
    private readonly ConcurrentDictionary<string, PickedFile> _picked = new();
    private readonly CancellationTokenSource _ending = new();
    private WebApplication? _app;
    private string? _theme;

    public EditorService(Library library, WebContent web, IEditorHost host)
    {
        Library = library;
        _web = web;
        _host = host;
        _pages = new EditorPages(web);
    }

    /// <summary>Another folder takes effect with the next design that is opened.</summary>
    public Library Library { get; set; }

    public int Port { get; private set; }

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
        MapPages(app);
        MapDesigns(app);
        MapTemplates(app);
        MapMedia(app);
        MapProgram(app);
        app.MapGet("/{**name}", File);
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

    private string Origin => $"http://127.0.0.1:{Port}";

    /// <summary>Opens a design; with the key, so that only the program can.</summary>
    public Uri AddressOf(long design, bool isDownload = false) => Enter($"/Designs/{design}/Designer{(isDownload ? "?download=1" : "")}");

    public Uri Enter(string path) => new($"{Origin}/app/enter?key={_key}&to={Uri.EscapeDataString(path)}");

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
    public bool AskToLeave() => Tell("leave", "");

    private bool Tell(string name, string data)
    {
        foreach (var line in _lines.Values) line.Writer.TryWrite((name, data));
        return !_lines.IsEmpty;
    }

    // ---------------------------------------------------------------------------------------- who may ask, and what goes wrong

    private async Task CheckAsync(HttpContext http, RequestDelegate next)
    {
        var headers = http.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.ContentSecurityPolicy = ContentRules;
        headers["Referrer-Policy"] = "same-origin";
        // Another site's name for this computer (DNS rebinding), a page of another site, another program: none of them has the key.
        var isOwn = http.Request.Host.Value == $"127.0.0.1:{Port}";
        var isEntering = http.Request.Path == "/app/enter" && Same(http.Request.Query["key"].ToString(), _key);
        if (!isOwn || !isEntering && !Same(http.Request.Cookies[Cookie] ?? "", _key))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
            && (http.Request.Headers.Origin.ToString() is { Length: > 0 } origin && origin != Origin || !Same(http.Request.Headers["RequestVerificationToken"].ToString(), _token)))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        try { await next(http); }
        catch (Exception exception) when (!http.Response.HasStarted && exception is not OperationCanceledException)
        {
            var (status, message) = exception switch
            {
                NotFoundException => (StatusCodes.Status404NotFound, exception.Message),
                RevisionConflictException => (StatusCodes.Status409Conflict, exception.Message),
                BizException => (StatusCodes.Status400BadRequest, exception.Message),
                JsonException or BadHttpRequestException or InvalidDataException => (StatusCodes.Status400BadRequest, "Die Anfrage ist beschädigt."),
                IOException or UnauthorizedAccessException => (StatusCodes.Status400BadRequest, Library.Folder.IsThere ? "Der Ordner lässt sich gerade nicht beschreiben: " + exception.Message : "Der Ordner mit deinen Designs ist nicht erreichbar."),
                _ => (StatusCodes.Status500InternalServerError, "Das hat nicht geklappt.")
            };
            if (status == StatusCodes.Status500InternalServerError) Failed?.Invoke(exception);
            http.Response.StatusCode = status;
            await http.Response.WriteAsJsonAsync(new { error = message, revision = (exception as RevisionConflictException)?.CurrentRevision }, Json);
        }
    }

    /// <summary>Something nobody expected: for the log.</summary>
    public event Action<Exception>? Failed;

    private static bool Same(string given, string wanted) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(wanted));

    private static IResult Answer(object value) => Results.Json(value, Json);

    private static async Task<T> BodyAsync<T>(HttpContext http) => await http.Request.ReadFromJsonAsync<T>(Json, http.RequestAborted) ?? throw new JsonException();

    private static async Task<byte[]> BytesAsync(HttpContext http)
    {
        using var content = new MemoryStream();
        await http.Request.Body.CopyToAsync(content, http.RequestAborted);
        return content.ToArray();
    }

    // ---------------------------------------------------------------------------------------- pages

    private void MapPages(WebApplication app)
    {
        app.MapGet("/app/enter", (string to, HttpContext http) =>
        {
            http.Response.Cookies.Append(Cookie, _key, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true });
            http.Response.Headers.CacheControl = "no-store";
            return to.StartsWith('/') && !to.StartsWith("//", StringComparison.Ordinal) ? Results.LocalRedirect(to) : Results.NotFound();
        });
        app.MapGet("/Designs/{id:long}/Designer", (long id) => Library.Designs.Read(id) is { } design ? Html(_pages.Designer(id, design.Name, _token, _theme)) : Leave(EditorExit.Start, null));
        app.MapGet("/Outputs/Run", (long design) => Library.Designs.Read(design) is { } found ? Html(_pages.Print(design, found.Name, _token, _theme)) : Leave(EditorExit.Start, null));
        app.MapGet("/", () => Leave(EditorExit.Start, null));
        app.MapGet("/Designs/Edit/{id:long}", (long id, string? tab) => Leave(tab == "history" ? EditorExit.Versions : EditorExit.Details, id));
        app.MapGet("/Brand", () => Leave(EditorExit.Brand, null));
        app.MapGet("/app/left", () => Leave(EditorExit.Left, null));
        app.MapGet("/health", () => Results.Text("Healthy"));
    }

    private static IResult Html(string page) => new NoStore(Results.Text(page, "text/html; charset=utf-8"));

    private IResult Leave(EditorExit exit, long? design)
    {
        _host.Leave(exit, design);
        return Html(_pages.Empty(_theme));
    }

    private sealed class NoStore(IResult page) : IResult
    {
        public Task ExecuteAsync(HttpContext http)
        {
            http.Response.Headers.CacheControl = "no-store";
            return page.ExecuteAsync(http);
        }
    }

    private IResult File(HttpContext http)
    {
        var name = http.Request.Path.Value!.TrimStart('/');
        if (name is "desktop.js" or "desktop.css") return Results.Text(WebContent.Text(name), name.EndsWith("js", StringComparison.Ordinal) ? "text/javascript; charset=utf-8" : "text/css; charset=utf-8");
        if (_web.TagOf(name) is not { } tag) return Results.NotFound();
        return Bytes(http, tag, () => _web.Read(name)!, ContentTypes.TryGetContentType(name, out var type) ? type : "application/octet-stream");
    }

    private static IResult Bytes(HttpContext http, string tag, Func<byte[]?> read, string type)
    {
        http.Response.Headers.ETag = $"\"{tag}\"";
        http.Response.Headers.CacheControl = http.Request.Query["v"].ToString() is { Length: > 0 } version && tag.StartsWith(version, StringComparison.OrdinalIgnoreCase) ? Immutable : Revalidate;
        if (http.Request.Headers.IfNoneMatch.ToString() == $"\"{tag}\"") return Results.StatusCode(StatusCodes.Status304NotModified);
        return read() is { } bytes ? Results.Bytes(bytes, type) : Results.NotFound();
    }

    // ---------------------------------------------------------------------------------------- designs

    private sealed record SaveBody(int Revision, JsonElement Document, bool Autosave = false);
    private sealed record CopyBody(JsonElement Document);
    private sealed record NameBody(string? Name);
    private sealed record SizeBody(double Width, double Height, string? Unit, bool Scale);
    private sealed record CreateBody(string? Preset, double? Width, double? Height, string? Unit, string? Name);

    private static string AddressOfDesigner(long id) => $"/Designs/{id}/Designer";

    private static IResult Saved((int Revision, DocumentResult Result) saved)
    {
        using var document = JsonDocument.Parse(saved.Result.Json!);
        return Answer(new { revision = saved.Revision, document = document.RootElement.Clone(), warnings = saved.Result.Warnings });
    }

    private void MapDesigns(WebApplication app)
    {
        app.MapGet("/api/designs/{id:long}", (long id) =>
        {
            var isTemplate = TemplateStore.IsTemplate(id);
            var design = isTemplate ? Library.Templates.DocumentOf(id) is { } made ? new DesignContent(id, Library.Templates.Find(id)!.Name, 1, made) : null : Library.Designs.Read(id);
            if (design is null) return Results.NotFound();
            using var document = JsonDocument.Parse(design.DocumentJson);
            return Answer(new { id, name = design.Name, revision = design.Revision, document = document.RootElement.Clone(), canEdit = !isTemplate, canManage = !isTemplate, spaceId = (long?)null, folderId = (long?)null, blank = design.IsBlank });
        });
        app.MapPost("/api/designs/{id:long}", async (long id, HttpContext http) =>
        {
            var body = await BodyAsync<SaveBody>(http);
            return Saved(Library.Designs.Save(id, body.Revision, body.Document.GetRawText(), body.Autosave));
        });
        app.MapPost("/api/designs/{id:long}/rename", async (long id, HttpContext http) => Answer(new { name = Library.Designs.Rename(id, (await BodyAsync<NameBody>(http)).Name) }));
        app.MapPost("/api/designs/{id:long}/copy", async (long id, HttpContext http) =>
        {
            var copy = Library.Designs.Copy(id, (await BodyAsync<CopyBody>(http)).Document.GetRawText());
            return Answer(new { id = copy, name = Library.Designs.Find(copy)!.Name, revision = 1 });
        });
        app.MapPost("/api/designs/{id:long}/thumbnail", async (long id, HttpContext http) =>
        {
            var png = await BytesAsync(http);
            if (png.Length > DesignLogic.MaxThumbnailBytes || png is not [0x89, 0x50, 0x4E, 0x47, ..]) throw new BizException("Das ist kein Vorschaubild.");
            Library.Designs.SaveThumbnail(id, png);
            return Answer(new { hash = AssetLogic.Sha256Hex(png) });
        });
        app.MapPost("/api/designs/{id:long}/resize", async (long id, HttpContext http) =>
        {
            var body = await BodyAsync<SizeBody>(http);
            return Saved(Library.Resize(id, body.Width, body.Height, body.Unit, body.Scale));
        });
        app.MapPost("/api/designs", async (HttpContext http) =>
        {
            var body = await BodyAsync<CreateBody>(http);
            var id = Library.Create(body.Preset, body.Width, body.Height, body.Unit, body.Name);
            return Answer(new { id, url = AddressOfDesigner(id) });
        });
        app.MapPost("/api/designs/{id:long}/use-template", (long id) =>
        {
            var made = Library.UseTemplate(id);
            return Answer(new { id = made, url = AddressOfDesigner(made) });
        });
        // A body in braces: without them ASP.NET takes the line for a handler that writes its answer itself, and throws this one away.
        app.MapPost("/api/outputs/adhoc", async (HttpContext http) =>
        {
            return Answer(PayloadOf(await BodyAsync<AdhocRequest>(http)));
        });
        // Data lists and catalogues of photos are things of a server.
        app.MapGet("/api/datalists", () => Answer(Array.Empty<object>()));
        app.MapGet("/api/catalogs", () => Answer(Array.Empty<object>()));
        app.MapGet("/api/icons", () => Answer(new { }));
    }

    /// <summary>What the print view draws: the design with the values of its fields, and where its pictures and fonts are.</summary>
    private object PayloadOf(AdhocRequest request)
    {
        var design = Library.Designs.Read(request.DesignId) ?? throw new NotFoundException();
        var document = DocumentValidator.Parse(design.DocumentJson) ?? throw new BizException("Das Design ist beschädigt.");
        var given = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in request.Values ?? new Dictionary<string, string>()) given[key] = value;
        var values = document.Fields.ToDictionary(field => field.Key, field => given.TryGetValue(field.Key, out var value) ? value ?? "" : field.Sample, StringComparer.Ordinal);
        var warnings = new List<string>();

        var imageFields = document.Fields.Where(field => field.Type == "image").Select(field => field.Key)
            .Concat(Placeholders.FieldsUsed(document).Where(usage => usage.Uses.Any(use => use.Kind is "image" or "strip")).Select(usage => usage.Key)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in AssetRefs.KeysOf(document).Concat(values.Where(pair => imageFields.Contains(pair.Key)).Select(pair => pair.Value.Trim().ToLowerInvariant())).Where(key => key.Length > 0).Distinct())
            if (Library.Pictures.Find(key) is { } picture) assets[key] = picture.Url;
            else warnings.Add($"Das Bild „{key}“ fehlt. Dort bleibt die Fläche leer.");

        var all = Library.Fonts.All();
        var fonts = new List<PayloadFont>();
        foreach (var family in Placeholders.FontFamilies(document))
        {
            var faces = all.Where(font => font.Family.Equals(family, StringComparison.OrdinalIgnoreCase)).ToList();
            if (faces.Count == 0) warnings.Add($"Die Schrift „{family}“ gibt es nicht: es wird eine Ersatzschrift verwendet.");
            fonts.AddRange(faces.Select(font => new PayloadFont(font.Family, font.Weight, font.Style, font.Url)));
        }

        var copies = Math.Clamp(request.Copies, 1, OutputPlan.MaxCopies);
        var pages = document.Pages.Count;
        if (OutputPlan.Units(copies, pages) > OutputPlan.MaxUnits) throw new BizException("Das sind zu viele Seiten für einen Druck.");
        using var content = JsonDocument.Parse(DocumentValidator.ToJson(document));
        return new
        {
            id = (long?)null, name = design.Name, designName = design.Name, mode = "single", format = string.Equals(request.Format, "png", StringComparison.OrdinalIgnoreCase) ? "png" : "print", dpi = Math.Clamp(request.Dpi ?? document.Dpi, 72, 600),
            cropMarks = false, scale = string.Equals(request.Scale, "none", StringComparison.OrdinalIgnoreCase) ? "none" : "fit", startPosition = 1, fileNamePattern = OutputLogic.DefaultFileNamePattern, document = content.RootElement.Clone(),
            sheet = (PayloadSheet?)null, labels = new[] { new PayloadLabel(null, copies, values) }, labelCount = copies, pages, unitCount = OutputPlan.Units(copies, pages), fonts, assets, icons = new { }, warnings
        };
    }

    // ---------------------------------------------------------------------------------------- formats and templates

    private static object Shape(FormatPreset format, bool isTile)
        => new { key = format.Key, name = format.Name, title = format.ShortName, group = format.Group, width = (double?)format.Width, height = (double?)format.Height, unit = format.Unit, icon = format.Icon, tile = isTile, custom = false, fold = format.Fold, note = format.Note };

    private object Shape(DesignRow template)
    {
        var format = FormatPresets.Find(template.TemplateFormat);
        return new
        {
            id = template.Id, name = template.Name, category = template.Category, description = template.Description, width = template.Width, height = template.Height, unit = template.Unit, size = template.Size,
            thumbnailUrl = Library.Templates.PreviewTagOf(template.Id) is { } tag ? $"/app/previews/{template.Id}?v={tag}" : null, family = template.TemplateFamily, familyName = template.TemplateFamilyName, variant = template.TemplateVariant,
            occasion = template.TemplateOccasion, tags = TemplateMeta.SplitTags(template.TemplateTags), format = template.TemplateFormat, formatName = format?.ShortName, formatNote = format is { Note.Length: > 0 } ? format.Note : null,
            fold = format?.Fold ?? "none", order = template.TemplateOrder, variants = template.Variants, colour = template.Colour, ratio = template.Ratio, canEdit = (bool?)null
        };
    }

    private void MapTemplates(WebApplication app)
    {
        app.MapGet("/api/formats", () => Answer(FormatPresets.Tiles.Select(format => Shape(format, true))
            .Append(new { key = FormatPresets.CustomKey, name = "Eigene Größe", title = "Eigene Größe", group = "Eigene", width = (double?)null, height = (double?)null, unit = "mm", icon = "dt:scaling", tile = true, custom = true })
            .Concat(FormatPresets.All.Where(format => !FormatPresets.IsTile(format.Key)).Select(format => Shape(format, false)))));
        app.MapGet("/api/templates", () => Answer(Library.Templates.Families.SelectMany(family => family.Variants).Select(Shape)));
        app.MapGet("/app/previews/{id:long}", (long id, HttpContext http) => Library.Templates.PreviewTagOf(id) is { } tag ? Bytes(http, tag, () => Library.Templates.PreviewOf(id), "image/webp") : Results.NotFound());
    }

    // ---------------------------------------------------------------------------------------- pictures, fonts, brand

    private static object Shape(AssetRow picture) => new
    {
        key = picture.Key, spaceId = picture.SpaceId, isBuiltIn = picture.IsBuiltIn, name = picture.Name, category = picture.Category, tags = picture.Tags, url = picture.Url, width = picture.Width, height = picture.Height, contentType = picture.ContentType
    };

    private void MapMedia(WebApplication app)
    {
        app.MapGet("/media/{key}", (string key, HttpContext http) =>
        {
            if (Library.Pictures.Find(key) is not { } picture) return Results.NotFound();
            // An SVG that is opened by itself runs nothing and loads nothing.
            if (picture.Extension == "svg") http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'";
            return Bytes(http, picture.ContentHash, () => Library.Pictures.Read(key), picture.ContentType);
        });
        app.MapGet("/api/assets", (string? q, string? category, string? sort, int? take, int? skip, string? group) =>
        {
            var found = Library.Pictures.Search(q, category, group);
            found = sort == "new" ? found.OrderByDescending(picture => picture.UpdateDate).ThenBy(picture => picture.Name) : found.OrderBy(picture => picture.Name, StringComparer.CurrentCultureIgnoreCase);
            return Answer(found.Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 60, 1, 500)).Select(Shape));
        });
        app.MapGet("/api/assets/groups", (string? q, string? category) => Answer(Library.Pictures.Search(q, category, null).Where(picture => picture.Name.Contains(" · ", StringComparison.Ordinal))
            .GroupBy(picture => picture.Name[..picture.Name.IndexOf(" · ", StringComparison.Ordinal)]).OrderBy(group => AssetMotifs.Rank(group.Key)).ThenBy(group => group.Key).Select(group => new { name = group.Key, count = group.Count() })));
        app.MapGet("/api/assets/resolve", (string? keys) => Answer((keys ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(500).Select(Library.Pictures.Find).OfType<AssetRow>()
            .DistinctBy(picture => picture.Key).ToDictionary(picture => picture.Key, picture => new { key = picture.Key, url = picture.Url, hash = picture.ContentHash, name = picture.Name, width = picture.Width, height = picture.Height, contentType = picture.ContentType })));
        app.MapGet("/api/motifs", (string? q, string? group, int? skip, int? take) =>
        {
            var page = MotifSearch.Page(Library.Pictures.Motifs, q, group, Math.Max(0, skip ?? 0), Math.Clamp(take ?? 48, 1, 200));
            return Answer(new
            {
                total = page.Total, groups = page.Groups.Select(found => new { name = found.Group, count = found.Count }),
                items = page.Motifs.Select(motif => new
                {
                    key = motif.Key, name = motif.Name, group = motif.Group,
                    variants = motif.Variants.Select(variant => new
                    {
                        key = variant.Asset.Key, name = variant.Asset.Name, url = variant.Asset.Url, width = variant.Asset.Width, height = variant.Asset.Height, category = variant.Asset.Category, isBuiltIn = true, colour = variant.Colour,
                        slug = variant.Colour is null ? null : AssetMotifs.Colours[variant.Colour]
                    })
                })
            });
        });
        app.MapPost("/api/assets/upload", async (HttpContext http) =>
        {
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var uploaded = new List<object>();
            var errors = new List<object>();
            foreach (var file in form.Files)
            {
                var name = Path.GetFileName(file.FileName);
                var result = file.Length > AssetLogic.MaxUploadFileBytes ? new AssetUploadResult(name, null, "Die Datei ist zu groß (höchstens 12 MB).", []) : Library.Pictures.Add(name, await ContentOf(file), form["category"]);
                if (result.Asset is { } picture) uploaded.Add(new { key = picture.Key, name = picture.Name, url = picture.Url, width = picture.Width, height = picture.Height, contentType = picture.ContentType, fileName = name, cleaned = result.Cleaned });
                else errors.Add(new { fileName = name, error = result.Error });
            }
            return Results.Json(new { uploaded, errors }, Json, statusCode: uploaded.Count > 0 ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest);
        });

        app.MapGet("/fonts/{name}", (string name, HttpContext http) =>
        {
            var at = name.IndexOf('-', StringComparison.Ordinal) + 1;
            var dot = name.LastIndexOf('.');
            if (at == 0 || dot <= at) return Results.NotFound();
            http.Response.Headers.CacheControl = Immutable;
            return Library.Fonts.Read(name[at..dot]) is { } bytes ? Results.Bytes(bytes, "font/" + name[(dot + 1)..]) : Results.NotFound();
        });
        app.MapGet("/fonts.css", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = Revalidate;
            return Results.Text(FontLogic.FontFaceCss(Library.Fonts.All()), "text/css; charset=utf-8");
        });
        app.MapGet("/api/fonts", () => Answer(Library.Fonts.All().Select(font => new { id = font.Id, family = font.Family, weight = font.Weight, style = font.Style, format = font.Format, url = font.Url, license = font.License, isBuiltIn = font.IsBuiltIn, spaceId = font.SpaceId })));
        app.MapPost("/api/fonts/upload", async (HttpContext http) =>
        {
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var uploaded = new List<object>();
            var errors = new List<object>();
            foreach (var file in form.Files)
            {
                var name = Path.GetFileName(file.FileName);
                var result = Library.Fonts.Add(name, await ContentOf(file));
                if (result.Font is { } font) uploaded.Add(new { id = font.Id, family = font.Family, weight = font.Weight, style = font.Style, format = font.Format, url = font.Url, license = font.License, isBuiltIn = font.IsBuiltIn, fileName = name });
                else errors.Add(new { fileName = name, error = result.Error });
            }
            return Results.Json(new { uploaded, errors }, Json, statusCode: uploaded.Count > 0 ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest);
        });

        app.MapGet("/api/brand", () => Answer(Shape(Library.Brand.Read())));
        app.MapPost("/api/brand", async (HttpContext http) =>
        {
            return Answer(Shape(Library.Brand.Write(await BodyAsync<BrandKit>(http))));
        });
    }

    private object Shape(BrandKit kit) => new
    {
        spaceId = (long?)null, colors = kit.Colors, fonts = new { heading = kit.Fonts.Heading, subheading = kit.Fonts.Subheading, body = kit.Fonts.Body }, logos = kit.Logos, logoAssets = kit.Logos.Select(Library.Pictures.Find).OfType<AssetRow>().Select(Shape)
    };

    private static async Task<byte[]> ContentOf(IFormFile file)
    {
        using var content = new MemoryStream();
        await file.CopyToAsync(content);
        return content.ToArray();
    }

    // ---------------------------------------------------------------------------------------- the line to the program

    private sealed record StateBody(long Design, string? State);
    private sealed record PickBody(string? Accept, bool Multiple);
    private sealed record ExportBody(long Design);

    private void MapProgram(WebApplication app)
    {
        app.MapGet("/app/commands", async (HttpContext http) =>
        {
            http.Response.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-store";
            var line = Channel.CreateUnbounded<(string Name, string Data)>();
            var id = Guid.NewGuid();
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, _ending.Token);
            _lines[id] = line;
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
            _host.Report(new EditorState(body.Design, body.State is "saved" or "readonly"));
            return Results.NoContent();
        });
        app.MapPost("/app/stay", () =>
        {
            _host.Stay();
            return Results.NoContent();
        });
        app.MapPost("/app/save", async (string name, HttpContext http) =>
        {
            await _host.SaveAsync(name, await BytesAsync(http));
            return Results.NoContent();
        });
        app.MapPost("/app/print", async (string name, HttpContext http) =>
        {
            await _host.PrintAsync(name, await BytesAsync(http));
            return Results.NoContent();
        });
        app.MapPost("/app/export", async (HttpContext http) =>
        {
            var (name, content) = Library.Export((await BodyAsync<ExportBody>(http)).Design);
            await _host.SaveAsync(name, content);
            return Results.NoContent();
        });
        app.MapPost("/app/pick", async (HttpContext http) =>
        {
            var body = await BodyAsync<PickBody>(http);
            _picked.Clear();
            var answer = new List<object>();
            foreach (var file in await _host.PickAsync(body.Accept ?? "", body.Multiple))
            {
                var id = Guid.NewGuid().ToString("N");
                _picked[id] = file;
                answer.Add(new { id, name = file.Name, type = ContentTypes.TryGetContentType(file.Name, out var type) ? type : "" });
            }
            return Answer(answer);
        });
        app.MapGet("/app/picked/{id}", (string id) => _picked.TryRemove(id, out var file) ? Results.Bytes(file.Content) : Results.NotFound());
    }

    public async ValueTask DisposeAsync()
    {
        await _ending.CancelAsync();
        if (_app is not null) await _app.DisposeAsync();
        _ending.Dispose();
    }
}
