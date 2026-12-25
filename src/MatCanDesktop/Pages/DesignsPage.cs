using Avalonia.Controls;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Storage;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>All designs of the folder.</summary>
internal sealed class DesignsPage : DesignPageBase
{
    private readonly MatListToolbar _toolbar = new(T("Designs suchen", "Search designs"));
    private readonly ComboBox _folder, _order;
    private readonly TileList _list = new();
    private readonly HashSet<long> _ticked = [];
    private IReadOnlyList<DesignEntry> _designs = [];
    private bool _isFilling;
    private int _reading;

    public DesignsPage(MainWindow window) : base(window, "Designs")
    {
        _folder = _toolbar.AddChoice(T("Ordner", "Folder"), [AllFolders]);
        _order = _toolbar.AddChoice(T("Reihenfolge", "Order"), [T("Zuletzt geändert", "Last changed"), "Name"]);
        _toolbar.Changed += (_, _) => { if (!_isFilling) ShowDesigns(isFresh: true); };
        Frame.SetToolbar(_toolbar);
        Frame.AddHeaderButton(Ui.IconButton("trash", T("Papierkorb", "Trash"), () => Window.Show(new TrashPage(Window))));
        Frame.AddHeaderButton(Ui.Button("download", T("Importieren", "Import"), () => _ = ImportAsync()));
        Frame.AddHeaderButton(Ui.Button("file-new", T("Neues Design", "New design"), () => Window.Show(new FormatsPage(Window)), isPrimary: true));
    }

    private static string AllFolders => T("Alle Ordner", "All folders");
    public override TextBox Search => _toolbar.SearchBox;
    public IReadOnlyList<Tile> Tiles => [.. _list.Tiles.OfType<Tile>()];

    public override void Refresh() => _ = TryAsync(async () =>
    {
        var (library, turn) = (Library, ++_reading);
        var isAway = Window.Core.Settings.Read().Folder.Length > 0 && !await Task.Run(() => library.Folder.IsThere);
        var designs = isAway ? [] : await Task.Run(library.Designs.List);
        if (turn != _reading) return;
        _designs = designs;
        _ticked.IntersectWith(designs.Select(design => design.Id));
        if (isAway)
        {
            Frame.ShowTools(false);
            Frame.Body = new MatEmptyState("hard-drive", T("Der Ordner ist gerade nicht da", "The folder is not there right now"), F("{0} ist nicht erreichbar. Ist das Laufwerk oder NAS an?", "{0} cannot be reached. Is the drive or NAS on?", library.Folder.Root), Ui.Button("refresh", T("Noch einmal versuchen", "Try again"), Refresh, isPrimary: true));
            return;
        }
        Frame.ShowTools(true);
        _toolbar.IsVisible = designs.Count > 0;
        if (designs.Count == 0)
        {
            Frame.Body = new MatEmptyState("image", T("Noch keine Designs", "No designs yet"), T("Beginne mit einem Format oder einer Vorlage.", "Begin with a format or a template."), Ui.Button("file-new", T("Neues Design", "New design"), () => _ = Window.GoAsync(MainWindow.Place.Start), isPrimary: true));
            return;
        }
        FillFolders();
        Frame.Body = _list;
        ShowDesigns(isFresh: false);
    });

    private void FillFolders()
    {
        List<string> folders = [AllFolders, .. _designs.Select(design => design.Folder).Where(folder => folder.Length > 0).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        _folder.IsVisible = folders.Count > 1;
        if (_folder.ItemsSource is IReadOnlyList<string> shown && shown.SequenceEqual(folders)) return;
        _isFilling = true;
        var chosen = _folder.SelectedItem as string;
        _folder.ItemsSource = folders;
        _folder.SelectedIndex = Math.Max(0, folders.IndexOf(chosen ?? ""));
        _isFilling = false;
    }

    private void ShowDesigns(bool isFresh)
    {
        var words = _toolbar.SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var folder = _folder.SelectedIndex > 0 ? (string)_folder.SelectedItem! : null;
        var found = _designs.Where(design => (folder is null || design.Folder == folder) && words.All(word => design.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || design.Folder.Contains(word, StringComparison.CurrentCultureIgnoreCase)));
        if (_order.SelectedIndex == 1) found = found.OrderBy(design => design.Name, StringComparer.CurrentCultureIgnoreCase);
        var shown = found.ToList();
        Frame.Subtitle = words.Length == 0 && folder is null ? null : shown.Count == 0 ? T("Nichts gefunden", "Nothing found") : F("{0} von {1}", "{0} of {1}", shown.Count, _designs.Count);
        _list.Show(shown, design => TileOf(design, isTicked => Tick(design.Id, isTicked), _ticked.Contains(design.Id)), isFresh);
        if (_ticked.Count > 0) ShowTicked();
    }

    private void Tick(long design, bool isTicked)
    {
        if (isTicked) _ticked.Add(design); else _ticked.Remove(design);
        ShowTicked();
    }

    private void ShowTicked()
    {
        if (_ticked.Count == 0)
        {
            Frame.SetFooter(null);
            return;
        }
        IReadOnlyList<DesignEntry> chosen = [.. _designs.Where(design => _ticked.Contains(design.Id))];
        void Clear()
        {
            _ticked.Clear();
            foreach (var tile in Tiles) tile.IsTicked = false;
            ShowTicked();
        }
        var remove = Ui.Button("trash", T("Löschen", "Delete"), () => { Clear(); _ = DeleteAsync(chosen); }, isDestructive: true);
        MatActionBar.SetSeparated(remove, true);
        var count = Ui.Text(F("{0} ausgewählt", "{0} selected", chosen.Count), wraps: false);
        count.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        Frame.SetFooter(new MatActionBar { Children = { count, Ui.Button("copy", T("Duplizieren", "Duplicate"), () => { Clear(); _ = CopyAsync(chosen); }), Ui.Button("x", T("Auswahl aufheben", "Clear selection"), Clear), remove } });
    }

    private Task ImportAsync() => TryAsync(async () =>
    {
        var files = await PickAsync(T("Design-Dateien wählen", "Choose design files"), true, "*" + LibraryFolder.Ending, "*.json");
        var library = Library;
        await Task.Run(() => { foreach (var (_, content) in files) library.Import(content); });
        if (files.Count > 0) Frame.Message.Show(files.Count == 1 ? T("Das Design ist importiert.", "The design has been imported.") : F("{0} Designs sind importiert.", "{0} designs have been imported.", files.Count), MatInfoSeverity.Success);
    });
}

/// <summary>What was deleted in the last month.</summary>
internal sealed class TrashPage : Page
{
    public TrashPage(MainWindow window) : base(window, T("Papierkorb", "Trash"), F("Nach {0} Tagen verschwindet ein Design von selbst.", "After {0} days a design disappears by itself.", DesignStore.KeptTrashDays)) =>
        Frame.AddHeaderButton(Ui.Button("back", T("Zurück", "Back"), () => _ = Window.GoAsync(MainWindow.Place.Designs)));

    public override void Refresh() => _ = TryAsync(async () =>
    {
        var library = Library;
        var trashed = await Task.Run(library.Designs.Trashed);
        if (trashed.Count == 0)
        {
            Frame.Body = new MatEmptyState("trash", T("Der Papierkorb ist leer", "The trash is empty"), T("Gelöschte Designs warten hier, falls du sie doch noch brauchst.", "Deleted designs wait here in case you need them after all."));
            return;
        }
        var card = Rows([.. trashed.Select(design => new MatSettingRow
        {
            Title = design.Name, Description = T("Gelöscht: ", "Deleted: ") + Ui.When(design.Deleted),
            Content = Ui.Button("restore", T("Wiederherstellen", "Restore"), () => _ = TryAsync(async () =>
            {
                await Task.Run(() => library.Designs.Restore(design.File));
                Refresh();
            }))
        })]);
        card.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Frame.Body = MatPage.FormBody(card);
    });
}
