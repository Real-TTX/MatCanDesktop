using Avalonia.Controls;
using Avalonia.Layout;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Storage;
using MatCanDesktop.Dialogs;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>A page that shows designs: their tiles and what can be done with them.</summary>
internal abstract class DesignPageBase(MainWindow window, string title, string? intro = null) : Page(window, title, intro)
{
    protected Tile TileOf(DesignEntry design, Action<bool>? ticked = null, bool isTicked = false) => new(design.Name, design.Folder.Length > 0 ? $"{design.Folder} · {Ui.When(design.Changed)}" : Ui.When(design.Changed), PictureOf(design.Thumbnail),
        () => _ = TryAsync(() => Window.OpenAsync(design.Id)), () => MenuOf(design), ticked, isTicked);

    protected static Control PictureOf(string? thumbnail) => thumbnail is not null ? Picture.OfFile(thumbnail) : new MatIcon { Icon = "image", Size = 34 }.Use(MatIcon.ForegroundProperty, "Mat.TextFaint");

    private IEnumerable<Control> MenuOf(DesignEntry design) =>
    [
        Ui.MenuItem("edit", T("Öffnen", "Open"), () => _ = TryAsync(() => Window.OpenAsync(design.Id))),
        Ui.MenuItem("info", T("Details und Verlauf", "Details and history"), () => Window.Show(new DetailsPage(Window, design.Id))),
        new Separator(),
        Ui.MenuItem("type", T("Umbenennen …", "Rename …"), () => _ = RenameAsync(design)),
        Ui.MenuItem("copy", T("Duplizieren", "Duplicate"), () => _ = CopyAsync([design])),
        Ui.MenuItem("download", T("Als PDF oder Bild …", "As PDF or picture …"), () => _ = TryAsync(() => Window.OpenAsync(design.Id, isDownload: true))),
        Ui.MenuItem("export", T("Exportieren …", "Export …"), () => _ = ExportAsync(design)),
        Ui.MenuItem("folder-open", ShowText, () => Ui.ShowInFolder(design.File)),
        new Separator(),
        Ui.MenuItem("trash", T("Löschen", "Delete"), () => _ = DeleteAsync([design]))
    ];

    protected static string ShowText => OperatingSystem.IsMacOS() ? T("Im Finder zeigen", "Show in Finder") : T("Im Ordner zeigen", "Show in folder");

    protected Task RenameAsync(DesignEntry design) => TryAsync(async () =>
    {
        if (await Dialog.AskNameAsync(Window, T("Design umbenennen", "Rename design"), design.Name, T("Umbenennen", "Rename")) is { } name) await Task.Run(() => Library.Designs.Rename(design.Id, name));
    });

    protected Task CopyAsync(IReadOnlyList<DesignEntry> designs) => TryAsync(() => Task.Run(() => { foreach (var design in designs) Library.Designs.Copy(design.Id); }));

    protected Task ExportAsync(DesignEntry design) => TryAsync(async () =>
    {
        var (name, content) = await Task.Run(() => Library.Export(design.Id));
        await Window.SaveFileAsync(name, content);
    });

    /// <summary>Into the trash; the line at the foot of the page brings them back.</summary>
    protected Task DeleteAsync(IReadOnlyList<DesignEntry> designs) => TryAsync(async () =>
    {
        var library = Library;
        var trashed = await Task.Run(() => designs.Select(design => library.Designs.Delete(design.Id)).ToList());
        OnDeleted(designs, () => TryAsync(() => Task.Run(() => trashed.ForEach(library.Designs.Restore))));
    });

    protected virtual void OnDeleted(IReadOnlyList<DesignEntry> designs, Func<Task> undo)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Ui.Text(designs.Count == 1 ? F("„{0}“ ist im Papierkorb.", "“{0}” is in the trash.", designs[0].Name) : F("{0} Designs sind im Papierkorb.", "{0} designs are in the trash.", designs.Count), wraps: false) } };
        line.Children[0].VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(Ui.Link(T("Rückgängig", "Undo"), () =>
        {
            Frame.SetFooter(null);
            _ = undo();
        }));
        Frame.SetFooter(line);
    }
}
