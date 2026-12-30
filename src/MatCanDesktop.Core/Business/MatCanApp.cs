using MatCanDesktop.Core.Editor;
using MatCanDesktop.Core.Infrastructure;
using MatCanDesktop.Core.Models;
using MatCanDesktop.Core.Server;
using MatCanDesktop.Core.Storage;
using MatDesktop;
using BizException = MatCan.Logic.BizException;

namespace MatCanDesktop.Core.Business;

/// <summary>Everything one running MatCan shares: its settings, its library and the service behind the editor.</summary>
public sealed class MatCanApp : IAsyncDisposable
{
    private readonly ILoggerFactory _logs;
    private readonly HttpClient _http;
    private readonly WebContent _web = new();
    private readonly TemplateStore _templates = new();
    private readonly TokenStore _token;
    private EditorService? _editor;

    public MatCanApp(AppPaths paths, string version, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        (Paths, Version, Time) = (paths, version, time ?? TimeProvider.System);
        _logs = LoggerFactory.Create(logging => logging.AddProvider(new FileLog(paths.LogFolder)));
        _http = new HttpClient(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
        Settings = new JsonFile<AppSettings>(paths.SettingsFile);
        Library = Open(Settings.Read().Folder is { Length: > 0 } chosen ? chosen : LibraryFolder.Suggested(paths));
        _token = new TokenStore(paths);
        if (Settings.Read().Server is { } known && Uri.TryCreate(known.Address, UriKind.Absolute, out var address)) Server = Join(address, known.Account, _token.Read, () => _token.IsLocked);
    }

    public AppPaths Paths { get; }
    public string Version { get; }
    public TimeProvider Time { get; }
    public JsonFile<AppSettings> Settings { get; }
    public Library Library { get; private set; }
    public TemplateStore Templates => _templates;
    /// <summary>A file of the editor as it is packed into this program; null for one there is not.</summary>
    public byte[]? WebFile(string name) => _web.Read(name);
    public EditorService Editor => _editor ?? throw new InvalidOperationException("The editor has not been started.");

    /// <summary>"light", "dark" or empty for the one of the system. The window and both editors have the same.</summary>
    public string Theme
    {
        get => Settings.Read().Theme;
        set
        {
            Settings.Update(settings => settings with { Theme = value });
            if (_editor is not null) _editor.Theme = OrSystem(value);
            if (Server is { } server) server.Theme = OrSystem(value);
        }
    }

    private static string? OrSystem(string theme) => theme.Length > 0 ? theme : null;

    /// <summary>The designs come from another folder now.</summary>
    public event Action? LibraryChanged;

    /// <summary>The MatCan server this computer is connected to, or null.</summary>
    public ServerConnection? Server { get; private set; }

    /// <summary>Another server, or none any more. Any thread.</summary>
    public event Action? ServerChanged;

    public ILogger<T> LogFor<T>() => _logs.CreateLogger<T>();

    public async Task StartEditorAsync(IEditorHost host)
    {
        var editor = _editor = new EditorService(Library, _web, host) { Theme = OrSystem(Theme) };
        editor.Failed += exception => LogFor<EditorService>().LogError(exception, "The editor asked for something that did not work");
        var port = Settings.Read().EditorPort;
        await editor.StartAsync(port);
        if (editor.Port != port) Settings.Update(settings => settings with { EditorPort = editor.Port });
        if (Server is { } server) _ = Task.Run(server.ForgetOldPictures);
    }

    /// <summary>Uses another folder for the designs. What is in the old one stays there.</summary>
    public void UseFolder(string folder)
    {
        var library = Open(folder);
        library.Folder.Prepare();
        Settings.Update(settings => settings with { Folder = library.Folder.Root });
        Library = library;
        if (_editor is not null) _editor.Library = library;
        LibraryChanged?.Invoke();
    }

    // ---------------------------------------------------------------------------------------- the server

    private string PictureFolder => Path.Combine(Paths.DataFolder, "server");

    private ServerConnection Join(Uri address, string account, Func<string?> key, Func<bool>? isKeyLocked = null) => new(address, account, key, isKeyLocked, PictureFolder, () => Settings.Read().Server?.EditorPort ?? 0,
        port => Settings.Update(settings => settings.Server is { } server ? settings with { Server = server with { EditorPort = port } } : settings), Time, exception => LogFor<ServerEditor>().LogError(exception, "The editor asked the server for something that did not work")) { Theme = OrSystem(Theme) };

    /// <summary>
    /// Connects this computer to a server: the person allows it in the browser, where they sign in as always. Until that has worked everything stays as it is. False when it was cancelled;
    /// what went wrong is an exception with a sentence.
    /// </summary>
    /// <param name="progress">Told the code the person compares, and the page.</param>
    public async Task<bool> ConnectAsync(string typed, Action<string> openBrowser, IProgress<MatDeviceStart> progress, CancellationToken cancellation)
    {
        var address = ServerAddress.Parse(typed);
        MatDeviceSignInResult result;
        using (var device = new MatDeviceClient(new MatDeviceClientOptions(address.GetLeftPart(UriPartial.Authority), ServerClient.ClientId, MatDeviceClient.DefaultDeviceName("MatCan")) { UserAgent = $"MatCan/{Version}" }))
            result = await device.SignInAsync(openBrowser, progress, cancellation);
        if (result.Outcome == MatDeviceOutcome.Cancelled) return false;
        if (result.Outcome != MatDeviceOutcome.SignedIn || result.Token is not { Length: > 0 } key)
        {
            LogFor<MatCanApp>().LogInformation("No connection to {Server}: {Outcome} ({Detail})", address, result.Outcome, result.Detail);
            throw new BizException(result.Outcome switch
            {
                MatDeviceOutcome.Denied => T("Du hast es im Browser abgelehnt.", "You refused it in the browser."),
                MatDeviceOutcome.Expired => T("Der Code ist abgelaufen. Versuche es noch einmal.", "The code has expired. Try again."),
                MatDeviceOutcome.Unreachable => T($"{ServerAddress.NameOf(address)} ist nicht erreichbar. Stimmt die Adresse?", $"{ServerAddress.NameOf(address)} cannot be reached. Is the address right?"),
                MatDeviceOutcome.NotSupported => T("Dieser Server ist kein MatCan, oder er braucht erst ein Update.", "This server is no MatCan, or it needs an update first."),
                _ => T("Das hat nicht geklappt. Versuche es noch einmal.", "That did not work. Try again.")
            });
        }

        // The server gives the key out once: whatever happens from here on, it is kept or given back.
        try
        {
            string account;
            using (var client = new ServerClient(address, () => key))
            {
                var info = await client.InfoAsync(cancellation);
                if (info.Product != "MatCan") throw new BizException(T("Unter dieser Adresse antwortet kein MatCan.", "No MatCan answers at this address."));
                account = info.AccountName;
            }
            _token.Save(key);
            var before = Server;
            var isSame = before?.Address == address && before.Account == account;
            // What the browser keeps of an unsaved design belongs to a port: another account gets another one.
            Settings.Update(settings => settings with { Server = new ServerSettings(address.GetLeftPart(UriPartial.Authority), account, isSame ? settings.Server?.EditorPort ?? 0 : 0), NewIn = isSame ? settings.NewIn : null });
            if (!isSame) ForgetPictures();
            Server = Join(address, account, () => key);
            if (before is not null) await before.DisposeAsync();
        }
        catch
        {
            using var client = new ServerClient(address, () => key);
            await SignOutAsync(client);
            throw;
        }
        ServerChanged?.Invoke();
        return true;
    }

    /// <summary>Ends the connection here and at the server. The designs stay there.</summary>
    public async Task DisconnectAsync()
    {
        if (Server is not { } server) return;
        Server = null;
        Settings.Update(settings => settings with { Server = null, NewIn = null });
        ServerChanged?.Invoke();
        await SignOutAsync(server.Client);
        await server.DisposeAsync();
        await Task.Run(_token.Delete);
        ForgetPictures();
    }

    /// <summary>Without an answer it stays in the list at the server, where the person can take it out.</summary>
    private async Task SignOutAsync(ServerClient client)
    {
        using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try { await client.SignOutAsync(soon.Token); }
        catch (Exception exception) when (exception is ServerAwayException or ServerLostException or BizException or MatCan.Logic.NotFoundException or OperationCanceledException) { LogFor<MatCanApp>().LogInformation("The server was not told: {Reason}", exception.Message); }
    }

    private void ForgetPictures()
    {
        try { if (Directory.Exists(PictureFolder)) Directory.Delete(PictureFolder, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private Library Open(string folder) => new(folder, Paths, _web, _templates, Time);

    public async ValueTask DisposeAsync()
    {
        if (_editor is not null) await _editor.DisposeAsync();
        if (Server is not null) await Server.DisposeAsync();
        _templates.Dispose();
        _web.Dispose();
        _http.Dispose();
        _logs.Dispose();
    }
}
