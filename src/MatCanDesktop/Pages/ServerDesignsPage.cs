using Avalonia.Controls;
using Avalonia.Threading;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Server;
using MatCanDesktop.Dialogs;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>A page about the server: it says what to do when nobody answers there.</summary>
internal abstract class ServerPageBase(MainWindow window, string title, string? intro = null) : Page(window, title, intro)
{
    protected ServerConnection? Server => Window.Core.Server;

    /// <summary>Reads what the page shows. Without an answer the page is about that.</summary>
    protected Task ReadAsync(Func<ServerConnection, Task> read) => TryAsync(async () =>
    {
        if (Server is not { } server) return;
        try { await read(server); }
        catch (ServerAwayException exception)
        {
            Frame.ShowTools(false);
            Frame.Body = new MatEmptyState(exception.IsKeyringLocked ? "key" : "server", exception.IsKeyringLocked ? T("Der Schlüsselbund ist gesperrt", "The keyring is locked") : T("Der Server antwortet nicht", "The server does not answer"), exception.Message, Ui.Button("refresh", T("Noch einmal versuchen", "Try again"), Refresh, isPrimary: true));
        }
        catch (ServerLostException)
        {
            Frame.ShowTools(false);
            Frame.Body = new MatEmptyState("plug", T("Die Verbindung wurde getrennt", "The connection has ended"), F("{0} kennt diesen Computer nicht mehr.", "{0} no longer knows this computer.", server.Name), Ui.Button("plug", T("Neu verbinden", "Connect again"), () => Window.Show(new ConnectPage(Window)), isPrimary: true));
        }
    });

    internal static Control PictureOf(ServerConnection server, ServerItem item) => item.IsFolder ? Symbol("folder", "Mat.AccentText") : item.Picture is null ? Symbol("image", "Mat.TextFaint") : new Picture(() => server.PictureOf(item));

    private static MatIcon Symbol(string icon, string colour) => new MatIcon { Icon = icon, Size = 34 }.Use(MatIcon.ForegroundProperty, colour);
}

/// <summary>The designs on the server: the areas of the person with their folders, and what others share.</summary>
internal sealed class ServerDesignsPage : ServerPageBase
{
    private const int Step = 60;
    private readonly MatListToolbar _toolbar = new(T("Auf dem Server suchen", "Search on the server"));
    private readonly ComboBox _area, _order;
    private readonly TileList _list = new();
    private readonly Ticks _ticks;
    private readonly Button _back;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private IReadOnlyList<ServerPlace> _places = [];
    private List<ServerItem> _items = [];
    private ServerFolder? _folder;
    private long? _folderId;
    private int _total, _turn;
    private bool _isFilling, _isFresh = true, _isReadingMore;

    public ServerDesignsPage(MainWindow window) : base(window, "Server")
    {
        _area = _toolbar.AddChoice(T("Bereich", "Area"), [T("Meine Designs", "My designs")]);
        _order = _toolbar.AddChoice(T("Reihenfolge", "Order"), [T("Zuletzt geändert", "Last changed"), "Name"]);
        _area.SelectionChanged += (_, _) => { if (!_isFilling) GoTo(null); };
        _order.SelectionChanged += (_, _) => Restart();
        _toolbar.SearchBox.TextChanged += (_, _) => { _typing.Stop(); _typing.Start(); };
        _typing.Tick += (_, _) => { _typing.Stop(); Restart(); };
        _list.EndReached += () => _ = ReadMoreAsync();
        _ticks = new Ticks(Frame, () => Tiles, Actions);
        Frame.SetToolbar(_toolbar);
        _back = Ui.Button("back", T("Zurück", "Back"), () => GoTo(_folder is { Way.Count: > 1 } folder ? folder.Way[^2].Id : null));
        _back.IsVisible = false;
        Frame.AddHeaderButton(_back);
        Frame.AddHeaderButton(Ui.IconButton("trash", T("Papierkorb", "Trash"), () => Window.Show(new ServerTrashPage(Window))));
        Frame.AddHeaderButton(Ui.Button("download", T("Importieren", "Import"), () => _ = ImportAsync()));
        Frame.AddHeaderButton(Ui.Button("file-new", T("Neues Design", "New design"), () => Window.Show(new FormatsPage(Window, target: Place is { CanCreate: true } place ? new Target(place.Id, _folderId, _folder?.Name ?? TargetChooser.NameOf(place)) : null)), isPrimary: true));
    }

    public override TextBox Search => _toolbar.SearchBox;
    public IReadOnlyList<Tile> Tiles => [.. _list.Tiles.OfType<Tile>()];

    /// <summary>Null for what others share.</summary>
    private ServerPlace? Place => _places.ElementAtOrDefault(_area.SelectedIndex);

    private void GoTo(long? folder)
    {
        _folderId = folder;
        _ticks.Clear();
        Restart();
    }

    private void Restart()
    {
        _isFresh = true;
        Refresh();
    }

    private ServerQuery Query(int offset, int limit) => new(Place is null && _places.Count > 0 ? "shared" : "space", Place?.Id, _folderId, _toolbar.SearchText, _order.SelectedIndex == 1, offset, limit);

    public override void Refresh()
    {
        var turn = ++_turn;
        _ = ReadAsync(async server =>
        {
            var places = await server.ReadPlacesAsync();
            if (turn != _turn) return;
            FillAreas(places);
            var isSearch = _toolbar.SearchText.Length > 0;
            var page = await server.Client.ListAsync(Query(0, _isFresh ? Step : Math.Max(Step, _items.Count)));
            if (turn != _turn) return;
            (_items, _total, _folder) = ([.. page.Items], page.Total, page.Folder);
            _ticks.Keep(_items.Select(item => item.Id));
            var area = Place is { } place ? TargetChooser.NameOf(place) : SharedName;
            Frame.Title = _folder?.Name ?? area;
            Frame.Subtitle = (_total == 1 ? T("1 Eintrag", "1 entry") : F("{0} Einträge", "{0} entries", _total)) + " · " + (_folder is null ? server.Name : string.Join(" › ", [server.Name, area, .. _folder.Way.SkipLast(1).Select(step => step.Name)]));
            _back.IsVisible = _folderId is not null;
            Frame.ShowTools(true);
            if (_items.Count > 0)
            {
                Frame.Body = _list;
                _list.Show(_items, TileOf, _isFresh);
                _isFresh = false;
            }
            else if (isSearch) Frame.Body = new MatEmptyState("search", T("Nichts gefunden", "Nothing found"), T("Versuche ein anderes Wort oder einen anderen Bereich.", "Try another word or another area."));
            else Frame.Body = Place is null ? new MatEmptyState("share", T("Noch nichts geteilt", "Nothing shared yet"), T("Hier steht, was andere für dich freigeben.", "What others share with you appears here."))
                : new MatEmptyState("image", T("Noch keine Designs", "No designs yet"), T("Beginne hier eines, oder kopiere eines von diesem Computer.", "Begin one here, or copy one from this computer."));
        });
    }

    private static string SharedName => T("Für mich freigegeben", "Shared with me");

    private void FillAreas(IReadOnlyList<ServerPlace> places)
    {
        if (_places.SequenceEqual(places) && _area.ItemCount == places.Count + 1) return;
        var chosen = Place?.Id;
        _isFilling = true;
        _places = places;
        _area.ItemsSource = places.Select(TargetChooser.NameOf).Append(SharedName).ToList();
        _area.SelectedIndex = Math.Max(0, places.ToList().FindIndex(place => place.Id == chosen));
        _isFilling = false;
    }

    private async Task ReadMoreAsync()
    {
        if (_isReadingMore || _items.Count >= _total || Server is not { } server) return;
        _isReadingMore = true;
        var turn = _turn;
        try
        {
            var page = await server.Client.ListAsync(Query(_items.Count, Step));
            if (turn != _turn) return;
            // One that moved up meanwhile is there already.
            var added = page.Items.Where(item => !_items.Exists(shown => shown.Id == item.Id && shown.Kind == item.Kind)).ToList();
            _items.AddRange(added);
            // An empty answer ends it, whatever the number said.
            _total = added.Count == 0 ? _items.Count : page.Total;
            _list.Append(added, TileOf);
        }
        // The next time somebody scrolls.
        catch (Exception exception) when (exception is ServerAwayException or ServerLostException or MatCan.Logic.BizException) { }
        finally { _isReadingMore = false; }
    }

    // ---------------------------------------------------------------------------------------- one design

    private Tile TileOf(ServerItem item)
    {
        var server = Server!;
        if (item.IsFolder) return new Tile(item.Name, T("Ordner", "Folder"), PictureOf(server, item), () => GoTo(item.Id));
        var isOthers = Place is not { IsPersonal: true } && !string.IsNullOrEmpty(item.Owner);
        return new Tile(item.Name, isOthers ? $"{item.Owner} · {Ui.When(item.Changed)}" : Ui.When(item.Changed), PictureOf(server, item), () => Open(item), () => MenuOf(server, item), isTicked => _ticks.Set(item.Id, isTicked), _ticks.Has(item.Id));
    }

    private void Open(ServerItem item, bool isDownload = false) => _ = TryAsync(() => Window.OpenOnServerAsync(item.Id, isDownload));

    private IEnumerable<Control> MenuOf(ServerConnection server, ServerItem item)
    {
        yield return Ui.MenuItem("edit", T("Öffnen", "Open"), () => Open(item));
        yield return Ui.MenuItem("external", T("Verlauf und Teilen im Browser", "History and sharing in the browser"), () => Ui.OpenExternal(server.PageOf(item.Id).ToString()));
        yield return new Separator();
        if (item.CanEdit) yield return Ui.MenuItem("type", T("Umbenennen …", "Rename …"), () => _ = RenameAsync(server, item));
        yield return Ui.MenuItem("copy", T("Duplizieren", "Duplicate"), () => _ = DuplicateAsync(server, [item]));
        yield return Ui.MenuItem("download", T("Als PDF oder Bild …", "As PDF or picture …"), () => Open(item, isDownload: true));
        yield return Ui.MenuItem("export", T("Exportieren …", "Export …"), () => _ = ExportAsync(server, item));
        yield return Ui.MenuItem("monitor", T("Auf diesen Computer kopieren", "Copy to this computer"), () => _ = CopyHereAsync(server, [item]));
        if (!item.CanManage) yield break;
        yield return new Separator();
        yield return Ui.MenuItem("trash", T("Löschen", "Delete"), () => _ = DeleteAsync(server, [item]));
    }

    private IReadOnlyList<Button> Actions()
    {
        var server = Server!;
        IReadOnlyList<ServerItem> chosen = [.. _items.Where(item => !item.IsFolder && _ticks.Has(item.Id))];
        void Then(Func<ServerConnection, IReadOnlyList<ServerItem>, Task> work)
        {
            _ticks.Clear();
            _ = work(server, chosen);
        }
        var remove = Ui.Button("trash", T("Löschen", "Delete"), () => Then(DeleteAsync), isDestructive: true);
        remove.IsEnabled = chosen.All(item => item.CanManage);
        return [Ui.Button("copy", T("Duplizieren", "Duplicate"), () => Then(DuplicateAsync)), Ui.Button("monitor", T("Auf diesen Computer kopieren", "Copy to this computer"), () => Then(CopyHereAsync)), remove];
    }

    private Task RenameAsync(ServerConnection server, ServerItem item) => TryAsync(async () =>
    {
        if (await Dialog.AskNameAsync(Window, T("Design umbenennen", "Rename design"), item.Name, T("Umbenennen", "Rename")) is not { } name) return;
        await server.Client.RenameAsync(item.Id, name);
        Refresh();
    });

    private Task DuplicateAsync(ServerConnection server, IReadOnlyList<ServerItem> items) => TryAsync(async () =>
    {
        foreach (var item in items) await server.Client.DuplicateAsync(item.Id);
        Refresh();
    });

    private Task ExportAsync(ServerConnection server, ServerItem item) => TryAsync(async () => await Window.SaveFileAsync(MatCan.Core.Documents.DesignPackageFormat.FileName(item.Name), await server.Client.ExportAsync(item.Id)));

    private Task CopyHereAsync(ServerConnection server, IReadOnlyList<ServerItem> items) => TryAsync(async () =>
    {
        var library = Library;
        Say(T("Wird kopiert …", "Copying …"), MatInfoSeverity.Info);
        foreach (var item in items)
        {
            var file = await server.Client.ExportAsync(item.Id);
            await Task.Run(() =>
            {
                var copy = library.Import(file);
                if (server.PictureOf(item) is { } picture) library.Designs.SaveThumbnail(copy, picture);
            });
        }
        Say(items.Count == 1 ? F("„{0}“ liegt jetzt auch auf diesem Computer.", "“{0}” is now on this computer too.", items[0].Name) : F("{0} Designs liegen jetzt auch auf diesem Computer.", "{0} designs are now on this computer too.", items.Count));
    });

    private Task DeleteAsync(ServerConnection server, IReadOnlyList<ServerItem> items) => TryAsync(async () =>
    {
        long[] ids = [.. items.Select(item => item.Id)];
        await server.Client.TrashAsync(ids);
        OfferUndo(items.Count == 1 ? F("„{0}“ ist im Papierkorb des Servers.", "“{0}” is in the trash of the server.", items[0].Name) : F("{0} Designs sind im Papierkorb des Servers.", "{0} designs are in the trash of the server.", items.Count), () => TryAsync(async () =>
        {
            await server.Client.RestoreAsync(ids);
            Refresh();
        }));
        Refresh();
    });

    private Task ImportAsync() => TryAsync(async () =>
    {
        var files = await PickAsync(T("Design-Dateien wählen", "Choose design files"), true, "*" + Core.Storage.LibraryFolder.Ending, "*.json");
        if (files.Count == 0 || Server is not { } server) return;
        Say(T("Wird importiert …", "Importing …"), MatInfoSeverity.Info);
        foreach (var (_, content) in files) await server.Client.ImportAsync(content, Place?.Id, _folderId);
        Say(files.Count == 1 ? T("Das Design ist importiert.", "The design has been imported.") : F("{0} Designs sind importiert.", "{0} designs have been imported.", files.Count));
        Refresh();
    });
}

/// <summary>What the person may bring back on the server.</summary>
internal sealed class ServerTrashPage : ServerPageBase
{
    public ServerTrashPage(MainWindow window) : base(window, T("Papierkorb auf dem Server", "Trash on the server")) =>
        Frame.AddHeaderButton(Ui.Button("back", T("Zurück", "Back"), () => _ = Window.GoAsync(MainWindow.Place.Server)));

    public override void Refresh() => _ = ReadAsync(async server =>
    {
        var trashed = (await server.Client.ListAsync(new ServerQuery("trash", Limit: 200))).Items;
        if (trashed.Count == 0)
        {
            Frame.Body = new MatEmptyState("trash", T("Der Papierkorb ist leer", "The trash is empty"), T("Gelöschte Designs warten hier, falls du sie doch noch brauchst.", "Deleted designs wait here in case you need them after all."));
            return;
        }
        var card = Rows([.. trashed.Select(item => new MatSettingRow
        {
            Title = item.Name, Description = item.Trashed is { } when ? T("Gelöscht: ", "Deleted: ") + Ui.When(when) : null,
            Content = Ui.Button("restore", T("Wiederherstellen", "Restore"), () => _ = TryAsync(async () =>
            {
                await server.Client.RestoreAsync([item.Id]);
                Refresh();
            }))
        })]);
        card.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Frame.Body = MatPage.FormBody(card);
    });
}
