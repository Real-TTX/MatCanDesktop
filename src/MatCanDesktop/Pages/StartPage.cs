using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using MatCan.Core.Documents;
using MatCan.Logic;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Server;
using MatCanDesktop.Core.Storage;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>What to begin with: a format, the last designs, a few templates.</summary>
internal sealed class StartPage : DesignPageBase
{
    private const int Recent = 8, Templates = 8;
    private readonly TilePanel _recent = new(), _onServer = new();
    private readonly StackPanel _recentPart, _serverPart;
    private readonly TargetChooser _target;
    private readonly Panel _drop = DropHint();

    public StartPage(MainWindow window) : base(window, T("Was möchtest du gestalten?", "What do you want to design?"), T("Beginne leer, nimm eine Vorlage oder mach dort weiter, wo du warst.", "Start empty, take a template or go on where you were."))
    {
        Frame.AddHeaderButton(_target = new TargetChooser(window));
        var formats = new TilePanel { MinTileWidth = 130 };
        formats.Children.AddRange(FormatPresets.Tiles.Select(FormatTile));
        formats.Children.Add(new Tile(T("Eigene Größe", "Your own size"), T("mm oder Pixel", "mm or pixels"), new FormatPicture(1, 1, "ruler"), () => Window.Show(new FormatsPage(Window, isOwnSize: true))) { PictureHeight = FormatPicture.Stage });
        _recentPart = Part(T("Zuletzt bearbeitet", "Recently edited"), T("Alle Designs", "All designs"), () => _ = Window.GoAsync(MainWindow.Place.Designs), _recent);
        _serverPart = Part(T("Zuletzt auf dem Server", "Recently on the server"), T("Alle auf dem Server", "All on the server"), () => _ = Window.GoAsync(MainWindow.Place.Server), _onServer);
        var templates = new TilePanel();
        templates.Children.AddRange(window.Core.Templates.Families.Where(family => family.First.TemplateOrder > 0).DistinctBy(family => family.Occasion).Take(Templates).Select(family => TemplatesPage.TileOf(Window, family)));
        var body = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                Spacing = 30, Margin = TileList.Room,
                Children =
                {
                    Part(T("Leer beginnen", "Start empty"), T("Alle Formate", "All formats"), () => Window.Show(new FormatsPage(Window)), formats), _recentPart, _serverPart,
                    Part(T("Mit einer Vorlage", "With a template"), T("Alle Vorlagen", "All templates"), () => _ = Window.GoAsync(MainWindow.Place.Templates), templates)
                }
            }
        };
        _recentPart.IsVisible = _serverPart.IsVisible = false;
        Frame.Body = new Panel { Children = { body, _drop } };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnFilesOver);
        AddHandler(DragDrop.DragOverEvent, OnFilesOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => _drop.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnFiles);
    }

    /// <summary>What happens when the picture is let go, over everything else of the page.</summary>
    private static Panel DropHint()
    {
        var line = new Rectangle { RadiusX = 12, RadiusY = 12, StrokeThickness = 1.5, StrokeDashArray = [3, 3] }.Use(Shape.StrokeProperty, "Mat.Accent").Use(Shape.FillProperty, "Mat.AccentSoft");
        var words = new StackPanel
        {
            Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { new MatIcon { Icon = "image", Size = 34, HorizontalAlignment = HorizontalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.AccentText"), Ui.Text(T("Neues Design mit diesem Bild", "New design with this picture"), "MatText.SectionTitle") }
        };
        // The page below must not show through the soft colour.
        return new Panel { IsVisible = false, IsHitTestVisible = false, Children = { new Border().Use(Border.BackgroundProperty, "Mat.Surface"), new Panel { Margin = TileList.Room, Children = { line, words } } } };
    }

    private void OnFilesOver(object? sender, DragEventArgs e)
    {
        var fits = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = fits ? DragDropEffects.Copy : DragDropEffects.None;
        _drop.IsVisible = fits;
        e.Handled = true;
    }

    private void OnFiles(object? sender, DragEventArgs e)
    {
        _drop.IsVisible = false;
        e.Handled = true;
        if (e.DataTransfer.TryGetFiles() is not { } all) return;
        _ = BeginWithAsync([.. all]);
    }

    /// <summary>A design that begins with what was dropped.</summary>
    internal Task BeginWithAsync(IReadOnlyList<IStorageItem> dropped) => TryAsync(async () =>
    {
        if (dropped is not [IStorageFile file]) throw new BizException(T("Zieh bitte ein einzelnes Bild hierher.", "Please drop a single picture here."));
        await Window.CreateWithAsync(file.Name, await file.ReadAsync(), _target.Chosen);
    });

    private Tile FormatTile(FormatPreset format) => new(Names.Of(format, isTile: true), Names.SizeOf(format), new FormatPicture(format.Width, format.Height, FormatPicture.IconOf(format.Icon)), () => _ = TryAsync(() => Window.CreateAsync(format, _target.Chosen))) { PictureHeight = FormatPicture.Stage };

    private static StackPanel Part(string title, string more, Action open, Control content)
    {
        var heading = Ui.Text(title, "MatText.SectionTitle");
        heading.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var link = Ui.Link(more, open);
        Grid.SetColumn(link, 1);
        return new StackPanel { Spacing = 12, Children = { new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { heading, link } }, content } };
    }

    public override void Refresh()
    {
        _target.Fill();
        _ = TryAsync(async () =>
        {
            var library = Library;
            Fill(_recentPart, _recent, await Task.Run(() => library.Designs.List().Take(Recent).ToList()), design => TileOf(design));
        });
        _ = ShowServerAsync();
    }

    /// <summary>Without an answer this part is not there: the page of the server says why.</summary>
    private async Task ShowServerAsync()
    {
        var server = Window.Core.Server;
        IReadOnlyList<ServerItem> items = [];
        try { if (server is not null) items = (await server.Client.ListAsync(new ServerQuery("recent", Limit: Recent))).Items; }
        catch (Exception exception) when (exception is ServerAwayException or ServerLostException or MatCan.Logic.BizException) { }
        if (server == Window.Core.Server) Fill(_serverPart, _onServer, items, item => new Tile(item.Name, Ui.When(item.Changed), ServerPageBase.PictureOf(server!, item), () => _ = TryAsync(() => Window.OpenOnServerAsync(item.Id))));
    }

    private static void Fill<T>(StackPanel part, TilePanel tiles, IReadOnlyList<T> items, Func<T, Tile> make)
    {
        part.IsVisible = items.Count > 0;
        tiles.Children.Clear();
        tiles.Children.AddRange(items.Select(make));
    }
}

/// <summary>Every size there is, and one's own.</summary>
internal sealed class FormatsPage : Page
{
    /// <param name="target">The place on the server somebody comes from.</param>
    public FormatsPage(MainWindow window, bool isOwnSize = false, Target? target = null) : base(window, T("Neues Design", "New design"), T("Wähle ein Format, oder gib deine eigene Größe ein.", "Choose a format, or enter your own size."))
    {
        var chooser = new TargetChooser(window, target);
        Frame.AddHeaderButton(chooser);
        Frame.AddHeaderButton(Ui.Button("back", T("Zurück", "Back"), () => _ = Window.GoAsync(MainWindow.Place.Start)));
        var (width, height) = (Number(210), Number(297));
        var unit = new ComboBox { ItemsSource = FormatPresets.Units, SelectedIndex = 0, MinWidth = 90 }.Named(T("Einheit", "Unit"));
        var make = Ui.Button("file-new", T("Erstellen", "Create"), () => _ = TryAsync(() => Window.CreateAsync((double)(width.Value ?? 0), (double)(height.Value ?? 0), (string)unit.SelectedItem!, chooser.Chosen)), isPrimary: true);
        StackPanel Field(string label, Control field) => new() { Spacing = 5, Children = { new TextBlock { Text = label, FontSize = MatTokens.Type.FsSm, FontWeight = Avalonia.Media.FontWeight.Medium }, field } };
        var own = Ui.Card(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Ui.Text(T("Eigene Größe", "Your own size"), "MatText.SectionTitle"),
                new WrapPanel { ItemSpacing = 12, LineSpacing = 12, Children = { Field(T("Breite", "Width"), width), Field(T("Höhe", "Height"), height), Field(T("Einheit", "Unit"), unit), Field("", make) } }
            }
        });
        var body = new StackPanel { Spacing = 26, Margin = TileList.Room, Children = { own } };
        foreach (var group in FormatPresets.All.GroupBy(format => format.Group).OrderBy(group => FormatPresets.GroupOrder(group.Key)))
        {
            var tiles = new TilePanel { MinTileWidth = 130 };
            tiles.Children.AddRange(group.Select(format => new Tile(Names.Of(format), Names.SizeOf(format), new FormatPicture(format.Width, format.Height, FormatPicture.IconOf(format.Icon)), () => _ = TryAsync(() => Window.CreateAsync(format, chooser.Chosen))) { PictureHeight = FormatPicture.Stage }));
            body.Children.Add(new StackPanel { Spacing = 12, Children = { Ui.Text(Names.Of(group.Key), "MatText.SectionTitle"), tiles } });
        }
        Frame.Body = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body };
        if (isOwnSize) AttachedToVisualTree += (_, _) => Ui.Post(() => width.Focus());
    }

    private static NumericUpDown Number(int value) => new() { Value = value, Minimum = 1, Maximum = 10_000, Increment = 1, FormatString = "0.##", Width = 130 };
}
