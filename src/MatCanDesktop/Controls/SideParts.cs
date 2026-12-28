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

namespace MatCanDesktop.Controls;

/// <summary>Draws the blocks of an area for <see cref="SideColumn"/>, which arranges them. What it does not know it leaves out: the page may be newer than the program.</summary>
internal sealed class SideParts(MatPictures pictures)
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
    public event Action<EditorBlock, SideTile, bool>? TilePressed;
    public event Action<EditorBlock, SideTile, int>? TileTurned;
    public event Action<EditorBlock, SideTile>? TileOpening;
    public event Action<EditorBlock, SideTile, DragPhase, PixelPoint>? TileDragged;

    /// <summary>Files are over the column.</summary>
    public bool IsOver { set { foreach (var drop in _drops) drop(value); } }

    public static TileLook LookOf(string? look) => look switch { "icon" => TileLook.Icon, "media" => TileLook.Media, "template" => TileLook.Template, "combo" => TileLook.Combo, "row" => TileLook.Row, _ => TileLook.Paper };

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

    private static bool IsWhole(EditorBlock block) => block.Key is not null && block.Kind switch
    {
        "chips" or "list" => block.Options is { Count: > 0 },
        "tiles" => block.Items is { Count: > 0 } items && !items.Contains(null),
        "colours" => block.Colours is { Count: > 0 },
        "hint" => block.Parts is { Count: > 0 },
        "search" or "heading" or "back" or "button" or "icon" or "drop" => true,
        _ => false
    };

    /// <summary>The same mark: the same control, filled anew.</summary>
    public static string MarkOf(EditorBlock block) => string.Join('\n', block.Kind, block.Key, block.Title, block.Text, block.Icon, block.Action, block.Main, block.Quiet, block.Small, block.Centred,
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
        _ => 12
    }, 0, 0);

    public void Fill(Part part, EditorBlock block)
    {
        part.Block = block;
        part.Fill(block);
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
            "list" => new Part(mark, List(block, Now, out var show), show),
            "pair" => Pair(mark, block, Now),
            "heading" => Heading(mark, block, Now),
            "back" => Back(mark, block, Now),
            "button" => Press(mark, block, Now),
            "hint" => Hint(mark, block, Now),
            "icon" => new Part(mark, new MatIcon { Icon = block.Icon is { } icon && OptionParts.HasIcon(icon) ? icon : "image", Size = 40, HorizontalAlignment = HorizontalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.AccentText"), _ => { }),
            "drop" => Drop(mark, block),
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
            else if (e.Key == Key.Escape) TopLevel.GetTopLevel(text)?.FocusManager?.ClearFocus();
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        return new Part(mark, text, one => text.Show(MatFormView.TextOf(one.Value) ?? ""));
    }

    private MatChoiceBox List(EditorBlock block, Func<EditorBlock> now, out Action<EditorBlock> show)
    {
        var list = new MatChoiceBox(block.Title ?? "") { Height = 34, HorizontalAlignment = HorizontalAlignment.Stretch };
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
        var node = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { words } };
        if (block.Action is { } action)
        {
            var all = Ui.Link(action, () => Pressed?.Invoke(now(), null)).Named(block.Label ?? action).Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
            (all.MinHeight, all.Padding) = (0, new Thickness(0, 2));
            Grid.SetColumn(all, 1);
            node.Children.Add(all);
        }
        return new Part(mark, node, _ => { });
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
        var words = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = block.Centred ? TextAlignment.Center : TextAlignment.Left }.Themed("MatText.Muted").Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        foreach (var part in block.Parts!.OfType<EditorPart>())
        {
            if (part.Link is not { } link)
            {
                words.Inlines!.Add(new Run(part.Text));
                continue;
            }
            var press = Ui.Link(part.Text ?? "", () => Pressed?.Invoke(now(), link)).Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
            (press.MinHeight, press.Padding) = (0, default);
            // On the line of the words around it.
            press.AttachedToVisualTree += (_, _) => TextBlock.SetBaselineOffset(press, new FormattedText("x", MatLanguage.Culture, FlowDirection.LeftToRight, new Typeface(press.FontFamily, weight: press.FontWeight), press.FontSize, null).Baseline);
            words.Inlines!.Add(new InlineUIContainer(press) { BaselineAlignment = BaselineAlignment.Baseline });
        }
        return new Part(mark, words, _ => { });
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
        grid.Dragged += (tile, phase, at) => TileDragged?.Invoke(now(), tile, phase, at);
        grid.NeedsMore += () => More?.Invoke(now());
        return new Part(mark, grid, one => grid.Show([.. one.Items!.OfType<EditorTile>()], LookOf(one.Look), one.Columns, one.More), grid);
    }
}
