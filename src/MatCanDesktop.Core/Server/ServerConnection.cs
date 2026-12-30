using MatCanDesktop.Core.Editor;

namespace MatCanDesktop.Core.Server;

/// <summary>How the server answered last.</summary>
public enum ServerReach { Unknown, There, Away, Lost, Locked }

/// <summary>The one server this MatCan is connected to: its designs, their pictures and the editor for them.</summary>
public sealed class ServerConnection : IAsyncDisposable
{
    private readonly string _pictures;
    private readonly Func<int> _port;
    private readonly Action<int> _keepPort;
    private readonly SemaphoreSlim _starting = new(1, 1);
    private readonly TimeProvider _time;
    private readonly Action<Exception> _log;
    private ServerEditor? _editor;
    private string? _theme;

    internal ServerConnection(Uri address, string account, Func<string?> key, Func<bool>? isKeyLocked, string pictures, Func<int> port, Action<int> keepPort, TimeProvider time, Action<Exception> log)
    {
        (Address, Account, _pictures, _port, _keepPort, _time, _log) = (address, account, pictures, port, keepPort, time, log);
        Client = new ServerClient(address, key, isKeyLocked)
        {
            Reached = reach =>
            {
                if (reach == Reach) return;
                Reach = reach;
                ReachChanged?.Invoke();
            }
        };
    }

    public Uri Address { get; }
    /// <summary>"matcan.example.com".</summary>
    public string Name => ServerAddress.NameOf(Address);
    public string Account { get; }
    public ServerClient Client { get; }

    public ServerReach Reach { get; private set; }
    /// <summary>Any thread.</summary>
    public event Action? ReachChanged;

    /// <summary>As <see cref="PageService.Theme"/>.</summary>
    public string? Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            if (_editor is { } editor) editor.Theme = value;
        }
    }

    /// <summary>The areas as they were seen last; empty before the server has answered.</summary>
    public IReadOnlyList<ServerPlace> Places { get; private set; } = [];

    /// <summary>There are other places than before.</summary>
    public event Action? PlacesChanged;

    public async Task<IReadOnlyList<ServerPlace>> ReadPlacesAsync(CancellationToken cancellation = default)
    {
        var places = await Client.PlacesAsync(cancellation);
        if (places.SequenceEqual(Places)) return Places;
        Places = places;
        PlacesChanged?.Invoke();
        return places;
    }

    /// <summary>The page of a design (its history, who it is shared with) for the browser of the system.</summary>
    public Uri PageOf(long design) => new(Address, $"/Designs/Edit/{design}");

    /// <summary>The preview of a design, kept on this computer until it changes. Called on a thread that may wait.</summary>
    public byte[]? PictureOf(ServerItem item)
    {
        if (item.Picture is not { Length: > 0 and <= 128 } word) return null;
        // The word comes from the server and becomes the name of a file.
        var file = word.All(char.IsAsciiLetterOrDigit) ? Path.Combine(_pictures, word + ".png") : null;
        if (file is not null && File.Exists(file)) return File.ReadAllBytes(file);
        byte[]? picture;
        try { picture = Client.PictureAsync(item.Id).GetAwaiter().GetResult(); }
        catch (Exception exception) when (exception is ServerAwayException or ServerLostException or MatCan.Logic.BizException) { return null; }
        if (picture is null || file is null) return picture;
        try
        {
            Directory.CreateDirectory(_pictures);
            var written = $"{file}.{Guid.NewGuid():N}";
            File.WriteAllBytes(written, picture);
            File.Move(written, file, overwrite: true);
        }
        // Kept or not, it is shown.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return picture;
    }

    /// <summary>Pictures nobody has fetched for a month.</summary>
    internal void ForgetOldPictures()
    {
        var old = _time.GetUtcNow().UtcDateTime.AddDays(-30);
        try { foreach (var file in new DirectoryInfo(_pictures).EnumerateFiles().Where(file => file.LastWriteTimeUtc < old)) file.Delete(); }
        // None yet, or another MatCan is at it.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The editor with a design of the server.</summary>
    public async Task<(PageService Service, Uri Address)> OpenAsync(long design, bool isDownload, IEditorHost host, CancellationToken cancellation = default)
    {
        await _starting.WaitAsync(cancellation);
        try
        {
            if (_editor is null)
            {
                var editor = new ServerEditor(Client, host, _time) { Theme = Theme };
                editor.Failed += _log;
                var port = _port();
                await editor.StartAsync(port);
                if (editor.Port != port) _keepPort(editor.Port);
                _editor = editor;
            }
        }
        finally { _starting.Release(); }
        return (_editor, await _editor.OpenAsync(design, isDownload, cancellation));
    }

    public async ValueTask DisposeAsync()
    {
        if (_editor is not null) await _editor.DisposeAsync();
        Client.Dispose();
        _starting.Dispose();
    }
}
