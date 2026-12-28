using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using MatCanDesktop.Core.Editor;
using MatDesktop;
using System.Text.Json;

namespace MatCanDesktop.Controls;

/// <summary>Draws the blocks of an area for <see cref="SideColumn"/>, one below the other. What it does not know it leaves out: the page may be newer than the program.</summary>
/// <param name="isInDialog">With room, and with the keys in everything.</param>
internal sealed class SideParts(MatPictures pictures, bool isInDialog = false)
{
    /// <param name="Mark">As long as it is the same, the block is only filled.</param>
    /// <param name="Fill">Puts in what can change.</param>
    public sealed record Part(string Mark, Control Node, Action<EditorBlock> Fill, TileGrid? Grid = null)
    {
        /// <summary>As the page describes it now: an event of the control speaks of this one.</summary>
        public EditorBlock Block { get; set; } = new("", "");
    }

    private readonly List<Action<bool>> _drops = [];

    public event Action<EditorBlock, string?>? Pressed;
    public event Action<EditorBlock, object?, bool>? Filled;
    public event Action<EditorBlock>? More;
    /// <summary>A field has the keys or gives them away.</summary>
    public event Action? KeysChanged;
    /// <summary>A field of a form has another value, and whether it still moves.</summary>
    public event Action<EditorBlock, string, object?, bool>? FieldFilled;
    /// <summary>Something is done with a layer: pick, more, eye, lock, fold, up, down.</summary>
    public event Action<EditorBlock, string, string>? LayerPressed;
    /// <summary>A layer goes above or below another one, or into it.</summary>
    public event Action<EditorBlock, string, string, string>? LayerMoved;
    /// <summary>A layer has another name.</summary>
    public event Action<EditorBlock, string, string>? LayerNamed;
    /// <summary>A field needs the keys: somebody has asked for it.</summary>
    public event Action<Control>? KeysWanted;
    public event Action<EditorBlock, SideTile, bool>? TilePressed;
    public event Action<EditorBlock, SideTile, int>? TileTurned;
    public event Action<EditorBlock, SideTile>? TileOpening;
    /// <summary>One of the words below a tile.</summary>
    public event Action<EditorBlock, SideTile, string>? TileLinked;
    public event Action<EditorBlock, SideTile, DragPhase, PixelPoint>? TileDragged;

    /// <summary>One of the people, or a button or a link of the row.</summary>
    public event Action<EditorBlock, string, string?>? PersonPressed;
    /// <summary>Something else was chosen at the end of the row.</summary>
    public event Action<EditorBlock, string, string>? PersonFilled;

    /// <summary>Files are over the column.</summary>
    public bool IsOver { set { foreach (var drop in _drops) drop(value); } }

    public static TileLook LookOf(string? look) => look switch { "icon" => TileLook.Icon, "media" => TileLook.Media, "template" => TileLook.Template, "combo" => TileLook.Combo, "row" => TileLook.Row, "sample" => TileLook.Sample, _ => TileLook.Paper };

    /// <summary>What can be drawn; two lists that stand beside each other are one.</summary>
    public static IEnumerable<EditorBlock> Rows(IReadOnlyList<EditorBlock?> blocks)
    {
        for (var at = 0; at < blocks.Count; at++)
        {
            if (blocks[at] is not { } block || !IsWhole(block)) continue;
            if (block is { Kind: "list", Pair: true } && at + 1 < blocks.Count && blocks[at + 1] is { Kind: "list", Pair: true } second && IsWhole(second))
            {
                at++;
                yield return new EditorBlock(block.Key + "\n" + second.Key, "pair") { Pairs = [block, second] };
            }
            else yield return block;
        }
    }

    internal static bool IsWhole(EditorBlock block) => block.Key is not null && block.Kind switch
    {
        "chips" or "list" => block.Options is { Count: > 0 },
        "tiles" => block.Items is { Count: > 0 } items && !items.Contains(null),
        "colours" => block.Colours is { Count: > 0 },
        "hint" => block.Parts is { Count: > 0 },
        "layers" => block.Rows is { Count: > 0 } rows && !rows.Contains(null),
        "buttons" => block.Buttons is { Count: > 0 } buttons && !buttons.Contains(null),
        "form" => block.Form?.Fields is { Count: > 0 },
        "step" => block is { Back: not null, On: not null },
        "people" => block.People is { Count: > 0 } people && !people.Contains(null) && people.All(person => person!.Key is not null),
        "copy" => block.Value.ValueKind == JsonValueKind.String,
        "text" => !string.IsNullOrEmpty(block.Text),
        "card" or "picture" or "alert" => true,
        "search" or "heading" or "back" or "button" or "icon" or "drop" => true,
        _ => false
    };

    /// <summary>The same mark: the same control, filled anew.</summary>
    public static string MarkOf(EditorBlock block) => block.Kind is "layers" or "form" or "card" ? block.Kind + "\n" + block.Key : block.Kind == "people" ? "people\n" + block.Key + "\n" + block.Look : string.Join('\n', block.Kind, block.Key, block.Title, block.Kind == "step" ? "" : block.Text, block.Icon, block.Action, block.Main, block.Quiet, block.Small, block.Centred,
        block.Buttons is null ? "" : string.Join('|', block.Buttons.Select(button => button?.Key + "=" + button?.Text)), block.Lines is null ? "" : string.Join('|', block.Lines.Select(line => line?.Text + "=" + line?.Action)), block.Kind == "list" ? block.Label : "",
        block.Kind is "chips" ? string.Join('|', block.Options!.Select(option => option?.Value + "=" + option?.Text)) : "", block.Kind == "hint" ? string.Join('|', block.Parts!.Select(part => part?.Text + "=" + part?.Link)) : "",
        block.Kind == "colours" ? string.Join('|', block.Colours!.Select(colour => colour?.Key)) : "");

    /// <summary>The room above a block.</summary>
    public static Thickness RoomOf(Part part, Part? before) => new(0, before is null ? part.Block.Kind == "icon" ? 20 : 0 : (before.Block.Kind, part.Block.Kind) switch
    {
        ("icon", _) => 12,
        (_, "icon") => 32,
        (_, "heading") when part.Block.Centred => 12,
        ("search" or "pair" or "chips", "heading") when !part.Block.Small => 16,
        (_, "heading") when part.Block.Small => 16,
        (_, "heading") => 22,
        ("heading", _) => 8,
        ("hint", "hint") => 8,
        ("form", "buttons") => 14,
        ("card", "card") => 8,
        ("people", "search") or ("search", "people") => 8,
        ("people", "people") or ("heading", "people") => 4,
        _ => 12
    }, 0, 0);

    public void Fill(Part part, EditorBlock block)
    {
        part.Block = block;
        part.Fill(block);
    }

    /// <summary>Draws what is new and fills what is there: somebody types in the search, or drags a tile.</summary>
    /// <param name="shown">What the panel holds.</param>
    public void Arrange(Panel panel, List<Part> shown, IReadOnlyList<EditorBlock?> blocks)
    {
        var old = shown.ToList();
        shown.Clear();
        foreach (var block in Rows(blocks))
        {
            var mark = MarkOf(block);
            var at = old.FindIndex(part => part.Mark == mark);
            var part = at >= 0 ? old[at] : Make(block);
            if (at >= 0) old.RemoveAt(at);
            Fill(part, block);
            shown.Add(part);
        }
        foreach (var part in old) panel.Children.Remove(part.Node);
        for (var i = 0; i < shown.Count; i++)
        {
            var node = shown[i].Node;
            node.Margin = RoomOf(shown[i], i == 0 ? null : shown[i - 1]);
            if (i < panel.Children.Count && panel.Children[i] == node) continue;
            panel.Children.Remove(node);
            panel.Children.Insert(i, node);
        }
    }

    public Part Make(EditorBlock block)
    {
        Part? made = null;
        // An event speaks of the block as it is then.
        EditorBlock Now() => made!.Block;
        var mark = MarkOf(block);
        made = block.Kind switch
        {
            "search" => Search(mark, block, Now),
            "chips" => Chips(mark, block, Now),
            "list" => Labelled(mark, block, Now),
            "layers" => Layers(mark, block, Now),
            "step" => Step(mark, Now),
            "buttons" => Buttons(mark, block, Now),
            "form" => Form(mark, block, Now),
            "picture" => Shown(mark, block),
            "card" => Card(mark, Now),
            "alert" => Alert(mark, block, Now),
            "pair" => Pair(mark, block, Now),
            "heading" => Heading(mark, block, Now),
            "back" => Back(mark, block, Now),
            "button" => Press(mark, block, Now),
            "hint" => Hint(mark, block, Now),
            "icon" => new Part(mark, new MatIcon { Icon = block.Icon is { } icon && OptionParts.HasIcon(icon) ? icon : "image", Size = 40, HorizontalAlignment = HorizontalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.AccentText"), _ => { }),
            "drop" => Drop(mark, block),
            "people" => People(mark, block, Now),
            "copy" => Copy(mark, block),
            "text" => Read(mark, block),
            "colours" => Colours(mark, block, Now),
            _ => Tiles(mark, Now)
        };
        return made;
    }

    // ---------------------------------------------------------------------------------------- fields

    private Part Search(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var name = block.Title ?? T("Suchen", "Search");
        var text = new MatTextField(name, 80, name) { VerticalContentAlignment = VerticalAlignment.Center, InnerLeftContent = new MatIcon { Icon = "search", Size = 16, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.TextMuted") };
        var clear = Ui.IconButton("x", T("Suche leeren", "Clear the search"), () =>
        {
            text.Text = "";
            text.Focus();
        });
        (clear.Width, clear.Height, clear.MinHeight, clear.Padding, clear.Focusable, clear.IsVisible) = (26, 26, 0, default, false, false);
        clear.Margin = new Thickness(0, 0, 4, 0);
        text.InnerRightContent = clear;
        text.TextChanged += (_, _) => clear.IsVisible = !string.IsNullOrEmpty(text.Text);
        text.Changed += value => Filled?.Invoke(now(), value, true);
        text.LostFocus += (_, _) => KeysChanged?.Invoke();
        text.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && !string.IsNullOrEmpty(text.Text)) text.Text = "";
            else if (now().First && e.Key == Key.Enter) Pressed?.Invoke(now(), "enter");
            else if (now().First && e.Key == Key.Down) KeyboardNavigationHandler.GetNext(text, NavigationDirection.Next)?.Focus(NavigationMethod.Directional);
            // In a dialog an empty search leaves the key to the window.
            else if (e.Key == Key.Escape && isInDialog) return;
            else if (e.Key == Key.Escape) TopLevel.GetTopLevel(text)?.FocusManager?.ClearFocus();
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        var said = "";
        return new Part(mark, text, one =>
        {
            var value = MatFormView.TextOf(one.Value) ?? "";
            // While somebody types the field is theirs, but what the page has heard and then changed itself is gone: one was found and taken.
            if (value != said && text.Text == said) text.Text = value;
            else text.Show(value);
            said = value;
        });
    }

    private MatChoiceBox List(EditorBlock block, Func<EditorBlock> now, out Action<EditorBlock> show)
    {
        var list = new MatChoiceBox(block.Title ?? "") { Height = 34, HorizontalAlignment = HorizontalAlignment.Stretch, Focusable = isInDialog };
        list.Chosen += value => Filled?.Invoke(now(), value, false);
        list.DropDownClosed += (_, _) => KeysChanged?.Invoke();
        var filled = "";
        show = one =>
        {
            var options = one.Options!.OfType<MatChoice>().ToList();
            var mark = string.Join('|', options.Select(option => option.Value + "=" + option.Text));
            if (mark != filled) list.Fill(options);
            filled = mark;
            list.IsEnabled = !one.Off;
            list.Show(MatFormView.TextOf(one.Value));
        };
        return list;
    }

    /// <summary>A list with words above it.</summary>
    private Part Labelled(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var list = List(block, now, out var show);
        return new Part(mark, block.Label is { Length: > 0 } label ? new StackPanel { Spacing = 4, Children = { MatOptions.Words(label), list } } : list, show);
    }

    private Part Pair(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var first = List(block.Pairs![0], () => now().Pairs![0], out var showFirst);
        var second = List(block.Pairs[1], () => now().Pairs![1], out var showSecond);
        Grid.SetColumn(second, 1);
        return new Part(mark, new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Children = { first, second } }, one =>
        {
            showFirst(one.Pairs![0]);
            showSecond(one.Pairs[1]);
        });
    }

    /// <summary>One row that goes on beyond the edge: the wheel, a finger or the buttons at its ends move it.</summary>
    private Part Chips(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var all = new List<(string Value, ToggleButton Chip)>();
        foreach (var option in block.Options!.OfType<MatChoice>())
        {
            var chip = MatOptions.Chip(option.Text);
            chip.Height = 30;
            chip.Focusable = isInDialog;
            chip.CornerRadius = new CornerRadius(15);
            chip.Click += (_, _) =>
            {
                Show(now());
                Filled?.Invoke(now(), option.Value, false);
            };
            all.Add((option.Value, chip));
            row.Children.Add(chip);
        }
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Button Turn(string icon, string text, HorizontalAlignment side, int by)
        {
            var button = Ui.IconButton(icon, text, () => scroll.Offset = scroll.Offset.WithX(Math.Clamp(scroll.Offset.X + by * scroll.Viewport.Width * 0.75, 0, Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width))));
            (button.Width, button.Height, button.MinHeight, button.Padding, button.Focusable, button.HorizontalAlignment, button.CornerRadius, button.BorderThickness) = (28, 28, 0, default, false, side, new CornerRadius(14), new Thickness(1));
            return button.Use(TemplatedControl.BackgroundProperty, "Mat.Surface").Use(TemplatedControl.BorderBrushProperty, "Mat.BorderStrong");
        }
        var back = Turn("chevron-left", T("Zurück", "Back"), HorizontalAlignment.Left, -1);
        var on = Turn("chevron-right", T("Weiter", "On"), HorizontalAlignment.Right, 1);
        void Fit() => (back.IsVisible, on.IsVisible) = (scroll.Offset.X > 1, scroll.Offset.X < scroll.Extent.Width - scroll.Viewport.Width - 1);
        scroll.ScrollChanged += (_, _) => Fit();
        // A wheel over them moves the panel as everywhere, sideways or with Shift the row.
        scroll.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            var by = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e.Delta.Y : 0;
            if (by != 0) scroll.Offset = scroll.Offset.WithX(Math.Clamp(scroll.Offset.X - by * 50, 0, Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width)));
            else if (scroll.Parent is Control above) above.RaiseEvent(new PointerWheelEventArgs(above, e.Pointer, (Visual)TopLevel.GetTopLevel(above)!, e.GetPosition(null), e.Timestamp, e.GetCurrentPoint(null).Properties, e.KeyModifiers, e.Delta) { RoutedEvent = InputElement.PointerWheelChangedEvent });
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        var node = new Panel { Children = { scroll, back, on } }.Named(block.Title ?? "");
        void Show(EditorBlock one)
        {
            var value = MatFormView.TextOf(one.Value);
            foreach (var (key, chip) in all) (chip.IsChecked, chip.IsEnabled) = (key == value, !one.Off);
        }
        return new Part(mark, node, Show);
    }

    // ---------------------------------------------------------------------------------------- words and buttons

    private Part Heading(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var words = new TextBlock { Text = block.Title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = block.Centred ? HorizontalAlignment.Center : HorizontalAlignment.Left, TextAlignment = block.Centred ? TextAlignment.Center : TextAlignment.Left }
            .Use(TextBlock.FontSizeProperty, block.Centred ? "Mat.FontSizeLg" : "Mat.FontSizeSm");
        if (block.Small) words.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        AutomationProperties.SetHeadingLevel(words, block.Small ? 3 : 2);
        var count = MatOptions.Words("");
        count.HorizontalAlignment = HorizontalAlignment.Right;
        var node = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { words, count } };
        if (block.Action is { } action)
        {
            var all = Ui.Link(action, () => Pressed?.Invoke(now(), null)).Named(block.Label ?? action).Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
            (all.MinHeight, all.Padding) = (0, new Thickness(0, 2));
            Grid.SetColumn(all, 1);
            node.Children.Add(all);
        }
        return new Part(mark, node, one => count.Text = one.Detail);
    }

    private Part Back(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var count = MatOptions.Words("");
        var button = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new MatIcon { Icon = "arrow-left", Size = 17, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = block.Title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, count } },
            HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 4), MinHeight = 0
        }.Themed("MatButton.Ghost").Named(block.Label ?? block.Title ?? "");
        button.Click += (_, _) => Pressed?.Invoke(now(), null);
        return new Part(mark, button, one => count.Text = one.Detail);
    }

    private Part Press(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var text = block.Text ?? "";
        var button = new Button { Content = block.Icon is { } icon && OptionParts.HasIcon(icon) ? new MatIconLabel(icon, text) : text, HorizontalAlignment = block.Centred ? HorizontalAlignment.Center : HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center }.Named(text);
        if (block.Main) button.Theme = Ui.Theme("MatButton.Primary");
        else if (block.Quiet) button.Theme = Ui.Theme("MatButton.Ghost");
        button.Click += (_, _) => Pressed?.Invoke(now(), null);
        ToolTip.SetTip(button, block.Title);
        return new Part(mark, button, one => button.IsEnabled = !one.Off);
    }

    private Part Hint(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var words = PeopleList.Line(block.Parts!, link => Pressed?.Invoke(now(), link));
        words.TextAlignment = block.Centred ? TextAlignment.Center : TextAlignment.Left;
        return new Part(mark, words, _ => { });
    }

    private Part People(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var list = new PeopleList(block.Look).Named(block.Title ?? "");
        list.Pressed += (key, part) => PersonPressed?.Invoke(now(), key, part);
        list.Chosen += (key, value) => PersonFilled?.Invoke(now(), key, value);
        return new Part(mark, list, one => list.Show([.. one.People!.OfType<EditorPerson>()]));
    }

    /// <summary>Words to take along. The window copies them: the page has not the keys while one lies above it.</summary>
    private static Part Copy(string mark, EditorBlock block)
    {
        var text = new TextBox { IsReadOnly = true, VerticalContentAlignment = VerticalAlignment.Center }.Named(block.Title ?? "");
        text.GotFocus += (_, _) => Ui.Post(text.SelectAll);
        var button = new Button { Content = new MatIconLabel(block.Icon is { } icon && OptionParts.HasIcon(icon) ? icon : "copy", block.Text ?? "") }.Named(block.Text ?? "");
        ToCopy(button, () => (text.Text ?? "", block.Done));
        Grid.SetColumn(button, 1);
        return new Part(mark, new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { text, button } }, one => text.Text = MatFormView.TextOf(one.Value));
    }

    /// <summary>A button that copies: for a moment it says that it has.</summary>
    public static void ToCopy(Button button, Func<(string Text, string? Done)> what) => button.Click += async (_, _) =>
    {
        if (TopLevel.GetTopLevel(button)?.Clipboard is not { } clipboard) return;
        var (words, done) = what();
        await clipboard.SetTextAsync(words);
        if (done is not { Length: > 0 } || button.Content is TextBlock) return;
        var (before, name) = (button.Content, AutomationProperties.GetName(button));
        AutomationProperties.SetLiveSetting(button, AutomationLiveSetting.Polite);
        var now = new TextBlock { Text = done };
        button.MinWidth = button.Bounds.Width;
        button.Content = now;
        button.Named(done);
        await Task.Delay(2000);
        if (button.Content != now) return;
        button.Content = before;
        button.Named(name ?? "");
    };

    /// <summary>A long text as it was written.</summary>
    private static Part Read(string mark, EditorBlock block)
    {
        var text = new SelectableTextBlock { Text = block.Text, TextWrapping = TextWrapping.Wrap }.Use(TextBlock.FontFamilyProperty, "Mat.Mono").Use(TextBlock.FontSizeProperty, "Mat.FontSizeXs").Use(TextBlock.ForegroundProperty, "Mat.Text");
        return new Part(mark, new Border { Child = text, Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(8) }.Use(Border.BackgroundProperty, "Mat.Surface2"), _ => { });
    }

    private Part Drop(string mark, EditorBlock block)
    {
        var line = new Rectangle { RadiusX = 12, RadiusY = 12, StrokeThickness = 1.5, StrokeDashArray = [3, 3] }.Use(Shape.StrokeProperty, "Mat.BorderStrong").Use(Shape.FillProperty, "Mat.Surface2");
        var title = new TextBlock { Text = block.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        var text = new TextBlock { Text = block.Text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }.Themed("MatText.Muted").Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        var words = new StackPanel { Spacing = 2, Margin = new Thickness(12, 16), Children = { new MatIcon { Icon = block.Icon is { } icon && OptionParts.HasIcon(icon) ? icon : "image", Size = 26, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) }.Use(MatIcon.ForegroundProperty, "Mat.AccentText"), title, text } };
        var node = new Panel { Children = { line, words } };
        void Over(bool isOver) => line.Use(Shape.StrokeProperty, isOver ? "Mat.Accent" : "Mat.BorderStrong").Use(Shape.FillProperty, isOver ? "Mat.AccentSoft" : "Mat.Surface2");
        node.AttachedToVisualTree += (_, _) => _drops.Add(Over);
        node.DetachedFromVisualTree += (_, _) => _drops.Remove(Over);
        return new Part(mark, node, one => node.Opacity = one.Off ? 0.5 : 1);
    }

    private Part Colours(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var colour in block.Colours!.OfType<EditorColour>())
        {
            var chip = new MatColorChip { Width = 24, Height = 24, CornerRadius = new CornerRadius(12) };
            chip.Show(colour.Key);
            var button = new Button { Content = chip, Padding = default, MinHeight = 0, MinWidth = 0, Width = 28, Height = 28, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(14) }.Themed("MatButton.Icon").Named(colour.Title ?? colour.Key);
            ToolTip.SetTip(button, colour.Title);
            button.Click += (_, _) => Pressed?.Invoke(now(), colour.Key);
            row.Children.Add(button);
        }
        return new Part(mark, row, one => row.IsEnabled = !one.Off);
    }

    private Part Tiles(string mark, Func<EditorBlock> now)
    {
        var grid = new TileGrid(pictures);
        grid.Pressed += (tile, isByKeys) => TilePressed?.Invoke(now(), tile, isByKeys);
        grid.Turned += (tile, variant) => TileTurned?.Invoke(now(), tile, variant);
        grid.Opening += tile => TileOpening?.Invoke(now(), tile);
        grid.Linked += (tile, link) => TileLinked?.Invoke(now(), tile, link);
        grid.Dragged += (tile, phase, at) => TileDragged?.Invoke(now(), tile, phase, at);
        grid.NeedsMore += () => More?.Invoke(now());
        return new Part(mark, grid, one => grid.Show([.. one.Items!.OfType<EditorTile>()], LookOf(one.Look), one.Columns, one.More), grid);
    }

    // ---------------------------------------------------------------------------------------- layers, fields and what belongs to them

    private Part Layers(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var list = new LayerList();
        list.Named(block.Title ?? T("Ebenen", "Layers"));
        list.Asked += (id, what) => LayerPressed?.Invoke(now(), id, what);
        list.Moved += (id, to, where) => LayerMoved?.Invoke(now(), id, to, where);
        list.Renamed += (id, name) => LayerNamed?.Invoke(now(), id, name);
        list.Typing += box => { if (box is not null) KeysWanted?.Invoke(box); else KeysChanged?.Invoke(); };
        return new Part(mark, list, one => list.Show([.. one.Rows!.OfType<EditorLayer>()], one.Off));
    }

    /// <summary>One of many: the one before, where one is, the one behind.</summary>
    private Part Step(string mark, Func<EditorBlock> now)
    {
        var text = MatOptions.Words("", isStrong: true);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        var back = Ui.IconButton("chevron-left", "", () => Pressed?.Invoke(now(), "back"));
        var on = Ui.IconButton("chevron-right", "", () => Pressed?.Invoke(now(), "on"));
        Grid.SetColumn(text, 1);
        Grid.SetColumn(on, 2);
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        return new Part(mark, new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { back, text, on } }, one =>
        {
            text.Text = one.Text;
            foreach (var (button, step) in new[] { (back, one.Back!), (on, one.On!) })
            {
                button.IsEnabled = !step.Off;
                button.Named(step.Title ?? "");
                ToolTip.SetTip(button, step.Title);
            }
        });
    }

    /// <summary>Beside each other; what deletes something stands apart.</summary>
    private Part Buttons(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var (left, right) = (new WrapPanel { ItemSpacing = 6, LineSpacing = 6 }, new StackPanel { VerticalAlignment = VerticalAlignment.Top });
        var all = new Dictionary<string, Button>(StringComparer.Ordinal);
        foreach (var one in block.Buttons!.OfType<EditorButton>())
        {
            var (text, icon) = (one.Text ?? "", one.Icon is { } name && OptionParts.HasIcon(name) ? name : null);
            var button = text.Length == 0 ? Ui.IconButton(icon ?? "ellipsis", one.Title ?? "") : new Button { Content = icon is null ? text : new MatIconLabel(icon, text) }.Named(text);
            (button.MinHeight, button.Height) = (0, 30);
            if (text.Length > 0) button.Padding = new Thickness(10, 0);
            button.Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
            if (one.Main) button.Theme = Ui.Theme("MatButton.Primary");
            else if (one.Danger) button.Themed("MatButton.Ghost").Use(TemplatedControl.ForegroundProperty, "Mat.DangerText");
            button.Click += (_, _) => Pressed?.Invoke(now(), one.Key);
            if (one.Title != text) ToolTip.SetTip(button, one.Title);
            all[one.Key] = button;
            (one.Danger ? right.Children : left.Children).Add(button);
        }
        Grid.SetColumn(right, 1);
        return new Part(mark, new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { left, right } }, one =>
        {
            foreach (var button in one.Buttons!.OfType<EditorButton>()) if (all.TryGetValue(button.Key, out var node)) node.IsEnabled = !button.Off;
        });
    }

    private Part Form(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        static MatForm Of(EditorBlock one) => new(one.Key, "options", "", "", false, [.. one.Form!.Fields!.OfType<MatField>()], []);
        var view = new MatFormView(Of(block), isInDialog, pictures);
        var fields = JsonSerializer.Serialize(view.Form.Fields);
        view.Filled += (key, value, isMoving) => FieldFilled?.Invoke(now(), key, value, isMoving);
        view.KeysChanged += () => KeysChanged?.Invoke();
        view.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape) || TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() is not TextBox text || e.Key == Key.Enter && text.AcceptsReturn) return;
            e.Handled = true;
            view.Flush();
            if (e.Key == Key.Enter && now().First) Pressed?.Invoke(now(), "enter");
            else TopLevel.GetTopLevel(view)?.FocusManager?.ClearFocus();
        }, RoutingStrategies.Tunnel);
        if (block.First) view.AttachedToVisualTree += (_, _) => Ui.Post(() => { if (view.First is { } first) KeysWanted?.Invoke(first); });
        var wrong = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm").Use(TextBlock.ForegroundProperty, "Mat.DangerText");
        AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Assertive);
        return new Part(mark, new StackPanel { Spacing = 8, Children = { view, wrong } }, one =>
        {
            var next = Of(one);
            if (JsonSerializer.Serialize(next.Fields) is var wanted && wanted != fields)
            {
                fields = wanted;
                view.Change(next);
            }
            view.Show(new MatFormState(one.Key, one.Form!.Values ?? new Dictionary<string, JsonElement>(), one.Form.Hidden ?? [], Off: one.Form.Off));
            (wrong.Text, wrong.IsVisible) = (one.Wrong, !string.IsNullOrEmpty(one.Wrong));
        });
    }

    /// <summary>A small picture and what it is called.</summary>
    private Part Shown(string mark, EditorBlock block)
    {
        var picture = new MatPicture(pictures, 28, 28) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = new MatIcon { Icon = block.Icon is { } name && OptionParts.HasIcon(name) ? name : "image", Size = 18 }.Use(MatIcon.ForegroundProperty, "Mat.TextFaint");
        var box = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = new Panel { Children = { icon, picture } } }.Use(Border.BorderBrushProperty, "Mat.Border").Use(Border.BackgroundProperty, "Mat.Surface2");
        var words = MatOptions.Words(block.Text ?? "").Use(TextBlock.FontFamilyProperty, "Mat.Mono");
        ToolTip.SetTip(words, block.Text);
        Grid.SetColumn(words, 1);
        return new Part(mark, new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { box, words } }, one =>
        {
            (picture.IsVisible, icon.IsVisible) = (one.Picture is not null, one.Picture is null);
            picture.Show(one.Picture);
        });
    }

    /// <summary>A thing with a name, a button at its corner and what belongs to it.</summary>
    private Part Card(string mark, Func<EditorBlock> now)
    {
        var title = new TextBlock { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.FontFamilyProperty, "Mat.Mono").Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        var tag = new TextBlock { FontWeight = FontWeight.Medium }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeXs").Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var pill = new Border { Child = tag, Padding = new Thickness(8, 2), CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center }.Use(Border.BackgroundProperty, "Mat.Surface3");
        var detail = new TextBlock { VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeXs").Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var more = MatOptions.IconToggle("settings", "");
        (more.Width, more.Height, more.Margin) = (30, 30, new Thickness(0, -4, -6, -4));
        more.Click += (_, _) =>
        {
            // On or off is what the page says.
            more.IsChecked = now().Open;
            Pressed?.Invoke(now(), null);
        };
        var label = MatOptions.Words("");
        Control[] parts = [title, pill, detail, more];
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
        for (var i = 0; i < parts.Length; i++) Grid.SetColumn(parts[i], i);
        pill.HorizontalAlignment = HorizontalAlignment.Left;
        title.MaxWidth = 120;
        head.Children.AddRange(parts);
        var inside = new StackPanel();
        List<Part> shown = [];
        var node = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = new StackPanel { Spacing = 8, Children = { new StackPanel { Spacing = 2, Children = { head, label } }, inside } } };
        return new Part(mark, node, one =>
        {
            (title.Text, tag.Text, pill.IsVisible, detail.Text, label.Text, label.IsVisible) = (one.Title, one.Tag, !string.IsNullOrEmpty(one.Tag), one.Detail, one.Label, !string.IsNullOrEmpty(one.Label));
            node.Named(one.Title ?? "").Use(Border.BorderBrushProperty, one.Open ? "Mat.BorderStrong" : "Mat.Border");
            (more.IsVisible, more.IsChecked) = (one.Action is not null, one.Open);
            if (one.Icon is { } icon && OptionParts.HasIcon(icon)) ((MatIcon)more.Content!).Icon = icon;
            more.Named(one.Action ?? "");
            ToolTip.SetTip(more, one.Action);
            ToolTip.SetTip(title, one.Title);
            Arrange(inside, shown, one.Blocks ?? []);
        });
    }

    /// <summary>Something is not as it should be, line by line with what can be done about it.</summary>
    private Part Alert(string mark, EditorBlock block, Func<EditorBlock> now)
    {
        var lines = new StackPanel { Spacing = 6, Children = { new TextBlock { Text = block.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm") } };
        for (var i = 0; i < (block.Lines?.Count ?? 0); i++)
        {
            if (block.Lines![i] is not { } line) continue;
            var words = new TextBlock { Text = line.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { words } };
            if (line.Action is { Length: > 0 } action)
            {
                var part = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var button = new Button { Content = action, MinHeight = 0, Height = 28, Padding = new Thickness(10, 0) }.Named(action + ": " + line.Text).Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
                button.Click += (_, _) => Pressed?.Invoke(now(), part);
                Grid.SetColumn(button, 1);
                row.Children.Add(button);
            }
            lines.Children.Add(row);
        }
        var icon = new MatIcon { Icon = "alert", Size = 17, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) }.Use(MatIcon.ForegroundProperty, "Mat.WarningText");
        Grid.SetColumn(lines, 1);
        return new Part(mark, new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { icon, lines } } }.Use(Border.BackgroundProperty, "Mat.WarningBg"), _ => { });
    }
}
