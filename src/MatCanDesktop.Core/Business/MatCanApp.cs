using MatCanDesktop.Core.Editor;
using MatCanDesktop.Core.Infrastructure;
using MatCanDesktop.Core.Models;
using MatCanDesktop.Core.Storage;

namespace MatCanDesktop.Core.Business;

/// <summary>Everything one running MatCan shares: its settings, its library and the service behind the editor.</summary>
public sealed class MatCanApp : IAsyncDisposable
{
    private readonly ILoggerFactory _logs;
    private readonly HttpClient _http;
    private readonly WebContent _web = new();
    private readonly TemplateStore _templates = new();
    private EditorService? _editor;

    public MatCanApp(AppPaths paths, string version, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        (Paths, Version, Time) = (paths, version, time ?? TimeProvider.System);
        _logs = LoggerFactory.Create(logging => logging.AddProvider(new FileLog(paths.LogFolder)));
        _http = new HttpClient(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
        Settings = new JsonFile<AppSettings>(paths.SettingsFile);
        Library = Open(Settings.Read().Folder is { Length: > 0 } chosen ? chosen : LibraryFolder.Suggested);
    }

    public AppPaths Paths { get; }
    public string Version { get; }
    public TimeProvider Time { get; }
    public JsonFile<AppSettings> Settings { get; }
    public Library Library { get; private set; }
    public TemplateStore Templates => _templates;
    public EditorService Editor => _editor ?? throw new InvalidOperationException("The editor has not been started.");

    /// <summary>The designs come from another folder now.</summary>
    public event Action? LibraryChanged;

    public ILogger<T> LogFor<T>() => _logs.CreateLogger<T>();

    public async Task StartEditorAsync(IEditorHost host)
    {
        var editor = new EditorService(Library, _web, host);
        editor.Failed += exception => LogFor<EditorService>().LogError(exception, "The editor asked for something that did not work");
        var port = Settings.Read().EditorPort;
        await editor.StartAsync(port);
        if (editor.Port != port) Settings.Update(settings => settings with { EditorPort = editor.Port });
        _editor = editor;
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

    private Library Open(string folder) => new(folder, Paths, _web, _templates, Time);

    public async ValueTask DisposeAsync()
    {
        if (_editor is not null) await _editor.DisposeAsync();
        _templates.Dispose();
        _web.Dispose();
        _http.Dispose();
        _logs.Dispose();
    }
}
