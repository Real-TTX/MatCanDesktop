using Avalonia.Controls;
using Avalonia.Layout;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Server;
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

    private IEnumerable<Control> MenuOf(DesignEntry design)
    {
        yield return Ui.MenuItem("edit", T("Öffnen", "Open"), () => _ = TryAsync(() => Window.OpenAsync(design.Id)));
        yield return Ui.MenuItem("info", T("Details und Verlauf", "Details and history"), () => Window.Show(new DetailsPage(Window, design.Id)));
        yield return new Separator();
        yield return Ui.MenuItem("type", T("Umbenennen …", "Rename …"), () => _ = RenameAsync(design));
        yield return Ui.MenuItem("copy", T("Duplizieren", "Duplicate"), () => _ = CopyAsync([design]));
        yield return Ui.MenuItem("download", T("Als PDF oder Bild …", "As PDF or picture …"), () => _ = TryAsync(() => Window.OpenAsync(design.Id, isDownload: true)));
        yield return Ui.MenuItem("export", T("Exportieren …", "Export …"), () => _ = ExportAsync(design));
        if (Window.Core.Server?.Places.Where(place => place.CanCreate).ToList() is { Count: > 0 } places) yield return ToServer(design, places);
        yield return Ui.MenuItem("folder-open", ShowText, () => Ui.ShowInFolder(design.File));
        yield return new Separator();
        yield return Ui.MenuItem("trash", T("Löschen", "Delete"), () => _ = DeleteAsync([design]));
    }

    private MenuItem ToServer(DesignEntry design, List<ServerPlace> places)
    {
        var item = Ui.MenuItem("server", T("Auf den Server kopieren", "Copy to the server"), () => { if (places.Count == 1) _ = CopyToServerAsync(design, places[0]); });
        if (places.Count > 1) foreach (var place in places) item.Items.Add(Ui.MenuItem(place.IsPersonal ? "user" : "users", TargetChooser.NameOf(place), () => _ = CopyToServerAsync(design, place)));
        return item;
    }

    private Task CopyToServerAsync(DesignEntry design, ServerPlace place) => TryAsync(async () =>
    {
        if (Window.Core.Server is not { } server) return;
        var library = Library;
        Say(F("„{0}“ wird kopiert …", "Copying “{0}” …", design.Name), MatInfoSeverity.Info);
        var (file, picture) = await Task.Run(() => (library.Export(design.Id).Content, Picture.AsPng(design.Thumbnail is { } thumbnail && File.Exists(thumbnail) ? File.ReadAllBytes(thumbnail) : null)));
        await server.Client.ImportAsync(file, place.Id, null, picture);
        Say(F("„{0}“ liegt jetzt auch auf dem Server in „{1}“.", "“{0}” is now on the server too, in “{1}”.", design.Name, TargetChooser.NameOf(place)));
    });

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

    protected virtual void OnDeleted(IReadOnlyList<DesignEntry> designs, Func<Task> undo) =>
        OfferUndo(designs.Count == 1 ? F("„{0}“ ist im Papierkorb.", "“{0}” is in the trash.", designs[0].Name) : F("{0} Designs sind im Papierkorb.", "{0} designs are in the trash.", designs.Count), undo);
}
