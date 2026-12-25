using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MatCan.Core.Documents;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Storage;
using MatCanDesktop.Dialogs;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>One design: how it looks, where it is, what it was before.</summary>
internal sealed class DetailsPage : DesignPageBase
{
    private readonly long _id;

    public DetailsPage(MainWindow window, long id) : base(window, "Design")
    {
        _id = id;
        Frame.AddHeaderButton(Ui.Button("back", T("Zurück", "Back"), () => _ = Window.GoAsync(MainWindow.Place.Designs)));
        Frame.AddHeaderButton(Ui.Button("edit", T("Öffnen", "Open"), () => _ = TryAsync(() => Window.OpenAsync(_id)), isPrimary: true));
    }

    public override void Refresh() => _ = TryAsync(async () =>
    {
        var library = Library;
        var (design, content, versions) = await Task.Run(() => (library.Designs.Find(_id), library.Designs.Read(_id), library.Designs.VersionsOf(_id)));
        if (design is null || content is null)
        {
            // Begun and never changed, or gone.
            await Window.GoAsync(MainWindow.Place.Designs);
            return;
        }
        var document = DocumentValidator.Parse(content.DocumentJson);
        Frame.Title = design.Name;
        var picture = new Border { Height = 260, CornerRadius = new CornerRadius(10), Padding = new Thickness(20), Child = PictureOf(design.Thumbnail) }.Use(Border.BackgroundProperty, "Mat.Surface2");
        var remove = Ui.Button("trash", T("Löschen", "Delete"), () => _ = DeleteAsync([design]), isDestructive: true);
        MatActionBar.SetSeparated(remove, true);
        var actions = new MatActionBar
        {
            Children =
            {
                Ui.Button("download", T("Als PDF oder Bild", "As PDF or picture"), () => _ = TryAsync(() => Window.OpenAsync(_id, isDownload: true))), Ui.Button("type", T("Umbenennen", "Rename"), () => _ = RenameAsync(design)),
                Ui.Button("copy", T("Duplizieren", "Duplicate"), () => _ = CopyAsync([design])), Ui.Button("export", T("Exportieren", "Export"), () => _ = ExportAsync(design)), Ui.Button("folder-open", ShowText, () => Ui.ShowInFolder(design.File)), remove
            }
        };
        var facts = new MatFacts { LabelWidth = 130, Facts = [
            new MatFact(T("Größe", "Size"), document is null ? "–" : Names.Size(document.Width, document.Height, document.Unit)), new MatFact(T("Seiten", "Pages"), document?.Pages.Count.ToString(Culture) ?? "–"),
            new MatFact(T("Geändert", "Changed"), Ui.When(design.Changed)), new MatFact(T("Datei", "File"), design.File, IsMono: true)] };
        var body = new StackPanel { Spacing = 18, Children = { picture, actions, facts, Section(T("Verlauf", "History")) } };
        if (versions.Count == 0) body.Children.Add(Ui.Text(T("Frühere Stände erscheinen hier, sobald du das Design änderst.", "Earlier versions appear here as soon as you change the design."), "MatText.Muted"));
        else
        {
            var tiles = new TilePanel();
            tiles.Children.AddRange(versions.Select(version => new Tile(Ui.When(version.Date), T("Wiederherstellen", "Restore"), PictureOf(version.Thumbnail), () => _ = GoBackAsync(version))));
            body.Children.Add(tiles);
        }
        Frame.Body = MatPage.FormBody(body, 1000);
    });

    private Task GoBackAsync(DesignVersion version) => TryAsync(async () =>
    {
        if (!await Dialog.AskAsync(Window, T("Diesen Stand wiederherstellen?", "Restore this version?"), F("Das Design sieht danach aus wie am {0}. Der heutige Stand bleibt im Verlauf.", "The design will look as it did on {0}. Today's version stays in the history.", version.Date.LocalDateTime.ToString("g", Culture)), T("Wiederherstellen", "Restore"))) return;
        var library = Library;
        await Task.Run(() => library.Designs.GoBackTo(_id, version));
    });

    protected override async void OnDeleted(IReadOnlyList<DesignEntry> designs, Func<Task> undo) => await Window.GoAsync(MainWindow.Place.Designs);
}
