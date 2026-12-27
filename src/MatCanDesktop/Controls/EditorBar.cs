using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using MatCanDesktop.Core.Editor;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>
/// The head of an open design, in the title bar: the way back, "Datei", undo and redo, the name with how it is saved, and what can be made of the design. It shows what the page reports
/// (<see cref="EditorState"/>) and says what was pressed; the page has no head of its own.
/// </summary>
internal sealed class EditorBar : Grid
{
    /// <summary>The logo and the name of the program beside it.</summary>
    public const double BrandWidth = 172;
    /// <summary>What the name of the design has at least before words of the buttons go.</summary>
    private const double RoomOfName = 230;

    private readonly Button _file, _undo, _redo, _name, _people, _series, _print, _download, _share, _copy;
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = Ui.Text("", wraps: false), _save = Ui.Text("", "MatText.Muted", wraps: false), _editors = Ui.Text("", wraps: false);
    private readonly StackPanel _left, _right;
    private readonly MatFreshMenu _menu;

    public EditorBar()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
        var chevron = new MatIcon { Icon = "chevron-down", Size = 14 };
        _file = Ghost(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = T("Datei", "File"), VerticalAlignment = VerticalAlignment.Center }, chevron } }, T("Datei", "File"));
        _file.Flyout = _menu = new MatFreshMenu(FileEntries) { Placement = PlacementMode.BottomEdgeAlignedLeft };
        _menu.Opening += (_, _) => MenuOpened?.Invoke();
        _undo = Icon("undo", T("Rückgängig (Strg+Z)", "Undo (Ctrl+Z)"), "undo");
        _redo = Icon("redo", T("Wiederholen (Strg+Y)", "Redo (Ctrl+Y)"), "redo");

        _title.FontWeight = FontWeight.SemiBold;
        _title.Use(TextBlock.ForegroundProperty, "Mat.Text");
        _name = Ghost(_title, T("Umbenennen", "Rename"));
        _name.Click += (_, _) => RenameAsked?.Invoke();
        _name.MinWidth = 0;
        (_save.VerticalAlignment, _save.Width, _save.FontSize) = (VerticalAlignment.Center, 122, MatTokens.Type.FsSm);
        AutomationProperties.SetLiveSetting(_save, AutomationLiveSetting.Polite);

        _people = Ghost(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new MatIcon { Icon = "users", Size = 18 }, _editors } }, "");
        _editors.VerticalAlignment = VerticalAlignment.Center;
        _people.Click += (_, _) => Pressed?.Invoke("people");
        _print = Icon("print", T("Drucken", "Print"), "print");
        _series = Labelled("database", T("Serie", "Series"), "series");
        _download = Labelled("download", T("Exportieren", "Export"), "download");
        _share = Labelled("share", T("Teilen", "Share"), "share");
        _copy = Labelled("copy", T("Kopie erstellen", "Make a copy"), "copy");
        _share.Theme = _copy.Theme = Ui.Theme("MatButton.Primary");

        var back = Ui.IconButton("back", T("Zurück", "Back"), () => BackAsked?.Invoke());
        Strong(back);
        _left = Row(back, _file, _undo, _redo);
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 0), Children = { _dot, _name, _save } };
        SetColumn(_name, 1);
        SetColumn(_save, 2);
        _right = Row(_people, _print, _series, _download, _share, _copy);
        _right.Spacing = 8;
        SetColumn(middle, 1);
        SetColumn(_right, 2);
        Children.AddRange([_left, middle, _right]);
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Show(null);
    }

    public event Action? BackAsked, RenameAsked, MenuOpened;
    /// <summary>In the words of <see cref="PageService.Press"/>.</summary>
    public event Action<string>? Pressed;

    /// <summary>What the page has reported last; null while it loads.</summary>
    public EditorState? State { get; private set; }

    /// <summary>For tests.</summary>
    public string DesignName => _title.Text ?? "";
    /// <summary>For tests.</summary>
    public string SaveText => _save.Text ?? "";

    public void CloseMenu() => _menu.Hide();

    /// <param name="state">Null while the page loads.</param>
    public void Show(EditorState? state)
    {
        State = state;
        var isDesign = state is { IsDesign: true };
        _file.IsVisible = _undo.IsVisible = _redo.IsVisible = _print.IsVisible = _download.IsVisible = _dot.IsVisible = isDesign;
        _file.IsEnabled = state is { File.Count: > 0 };
        (_undo.IsEnabled, _redo.IsEnabled) = (state is { CanUndo: true }, state is { CanRedo: true });
        _title.Text = state?.Name;
        _name.IsHitTestVisible = _name.Focusable = state is { CanRename: true };
        bool Offers(string what) => state?.Offers.Contains(what) == true;
        (_series.IsVisible, _share.IsVisible, _copy.IsVisible) = (Offers("series"), Offers("share"), Offers("copy"));
        // One button counts most: sharing where there is somebody to share with.
        var isFirst = !_share.IsVisible && !_copy.IsVisible;
        if (isFirst) _download.Theme = Ui.Theme("MatButton.Primary"); else _download.ClearValue(ThemeProperty);
        _people.IsVisible = state?.People is not null;
        _editors.Text = state is { Editors: > 0 } ? state.Editors.ToString(Culture) : "";
        _editors.IsVisible = state is { Editors: > 0 };
        if (state?.People is { } people)
        {
            ToolTip.SetTip(_people, people);
            _people.Named(people);
        }
        var (colour, words) = SaveOf(state?.Save);
        _dot.Use(Shape.FillProperty, colour);
        _save.Text = words;
        ToolTip.SetTip(_dot, words);
        Fit(Bounds.Width);
    }

    private static (string Colour, string Words) SaveOf(string? save) => save switch
    {
        "saved" => ("Mat.Success", T("Gespeichert", "Saved")),
        "dirty" or "saving" => ("Mat.Accent", T("Wird gespeichert …", "Saving …")),
        "offline" => ("Mat.Warning", T("Keine Verbindung", "No connection")),
        "error" => ("Mat.Danger", T("Nicht gespeichert", "Not saved")),
        "conflict" => ("Mat.Warning", T("Woanders geändert", "Changed elsewhere")),
        "readonly" => ("Mat.TextFaint", T("Nur ansehen", "View only")),
        _ => ("Mat.TextFaint", "")
    };

    /// <summary>
    /// Where it is narrow words go: the ones beside icons, how it is saved (the dot stays), at last the one of the main button and the printer, which is in the menu too.
    /// </summary>
    private void Fit(double width)
    {
        if (width <= 0) return;
        Button[] others = _download.Theme is null ? [_series, _download] : [_series], all = [_series, _download, _share, _copy];
        var isDesign = State is { IsDesign: true };
        (bool HasSave, bool HasPrint, Button[] Bare)[] ways = [(true, true, []), (true, true, others), (false, true, others), (false, true, all), (false, false, all)];
        foreach (var way in ways)
        {
            (_save.IsVisible, _print.IsVisible) = (isDesign && way.HasSave, isDesign && way.HasPrint);
            foreach (var button in all)
            {
                var isBare = way.Bare.Contains(button);
                ((MatIconLabel)button.Content!).IsTextVisible = !isBare;
                if (isBare) button.Padding = new Thickness(8, 0); else button.ClearValue(Button.PaddingProperty);
                // A control tells the one around it only when it is measured again; without this the row has its old width.
                for (Layoutable? part = (MatIconLabel)button.Content; part is not null && part != _right; part = part.GetVisualParent() as Layoutable) part.Measure(Size.Infinity);
            }
            _left.Measure(Size.Infinity);
            _right.Measure(Size.Infinity);
            if (width - _left.DesiredSize.Width - _right.DesiredSize.Width - (_save.IsVisible ? _save.Width : 0) >= RoomOfName) return;
        }
    }

    private IEnumerable<Control> FileEntries()
    {
        if (State is not { } state) yield break;
        for (var at = 0; at < state.File.Count; at++)
        {
            var entry = state.File[at];
            if (entry is null)
            {
                yield return new Separator();
                continue;
            }
            var press = $"file:{entry.Id ?? at.ToString(CultureInfo.InvariantCulture)}";
            var (icon, words) = WordsOf(entry);
            var item = Ui.MenuItem(icon, entry.Id is null ? words : entry.Label, () => Pressed?.Invoke(press));
            item.IsEnabled = !entry.IsDisabled;
            if (entry is { IsDisabled: true, Reason: { } reason })
            {
                ToolTip.SetTip(item, reason);
                ToolTip.SetShowOnDisabled(item, true);
            }
            yield return item;
        }
    }

    /// <summary>The entry in the icons of the program. Its words are for the page of an older server, which has them only in German and with a download.</summary>
    private static (string Icon, string Words) WordsOf(EditorCommand entry) => entry.Icon switch
    {
        "file-plus" => ("file-new", T("Neues Design …", "New design …")),
        "copy-plus" => ("copy", T("Kopie erstellen", "Make a copy")),
        "scaling" => ("crop", T("Größe ändern …", "Change size …")),
        "download" => ("download", T("Exportieren …", "Export …")),
        "printer" => ("print", T("Drucken", "Print")),
        "file-down" => ("export", T("Als Datei weitergeben …", "Pass on as a file …")),
        "images" => ("image", T("Bildnachweise …", "Picture credits …")),
        "sliders-horizontal" => ("info", T("Eigenschaften", "Properties")),
        "file-clock" => ("clock", T("Verlauf", "History")),
        "keyboard" => ("keyboard", T("Tastenkürzel", "Keyboard shortcuts")),
        _ => ("chevron-right", entry.Label)
    };

    private static StackPanel Row(params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        row.Children.AddRange(buttons);
        return row;
    }

    private static Button Ghost(Control content, string words) => Strong(new Button { Content = content, Padding = new Thickness(10, 0), VerticalAlignment = VerticalAlignment.Center }.Themed("MatButton.Ghost").Named(words), words);

    private Button Icon(string icon, string words, string press) => Strong(Ui.IconButton(icon, words, () => Pressed?.Invoke(press)));

    private Button Labelled(string icon, string words, string press)
    {
        var button = Ui.Button(icon, words, () => Pressed?.Invoke(press));
        ToolTip.SetTip(button, words);
        return button;
    }

    /// <summary>What belongs to the open design is no side matter: the colour of the text, not the muted one.</summary>
    private static Button Strong(Button button, string? tip = null)
    {
        button.Use(Button.ForegroundProperty, "Mat.Text");
        if (tip is { Length: > 0 }) ToolTip.SetTip(button, tip);
        return button;
    }
}
