using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatCanDesktop.Core.Editor;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>
/// The column at the left of the open design: the areas (Vorlagen, Elemente, Text ...) and what is in the open one. The page describes it (<see cref="EditorSide"/>, docs/HOST.md in MatCan, "The column"),
/// this draws it and sends what somebody does as an order. What is dragged out of it hangs on the pointer in two halves: here the window draws it, over the design the page. A page from before that contract
/// keeps its own column, then this one stays away.
/// </summary>
internal sealed class SideColumn : Panel
{
    public const double AreasWidth = 84, ColumnWidth = 340;

    private readonly Func<SideOrder, bool> _tell;
    private readonly MatOrders _orders;
    private readonly SideParts _parts;
    private readonly StackPanel _areas = new() { Spacing = 2, Margin = new Thickness(4, 8) };
    private readonly Border _column;
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, FontWeight = FontWeight.SemiBold };
    private readonly Button _back, _close;
    private readonly StackPanel _body = new() { Margin = new Thickness(16, 12, 16, 32) };
    private readonly ScrollViewer _scroll;
    private readonly Ghost _ghost;
    private readonly List<SideParts.Part> _shown = [];
    private EditorSide? _side;
    private (string Id, string Mark, MatFormView View)? _form;
    private (Flyout Flyout, string Block, string Item, TileGrid Grid)? _variants;
    private bool _isAsked, _isByKeys;

    /// <param name="tell">Sends an order to the page; false when there is none.</param>
    /// <param name="pictures">The ones of the row of options: the page makes them all.</param>
    public SideColumn(Func<SideOrder, bool> tell, MatPictures pictures)
    {
        _tell = tell;
        _orders = new MatOrders((_, order) => _tell((SideOrder)order));
        Pictures = pictures;
        _parts = new SideParts(pictures);
        _parts.Pressed += (block, part) => Ask("press", key: block.Key, part: part);
        _parts.Filled += (block, value, isMoving) =>
        {
            _orders.Send("fill", n => new SideOrder(n, "fill", Key: block.Key, Value: value), isMoving);
            if (block.Kind != "search") _isAsked = true;
        };
        _parts.More += block => _orders.Send("more", n => new SideOrder(n, "more", Key: block.Key));
        _parts.KeysChanged += () => Done?.Invoke();
        _parts.KeysWanted += field =>
        {
            _isAsked = false;
            Opened?.Invoke();
            field.Focus(NavigationMethod.Tab);
        };
        _parts.FieldFilled += (block, field, value, isMoving) => _orders.Send("fill", n => new SideOrder(n, "fill", Key: block.Key, Item: field, Value: value, Moving: isMoving), isMoving);
        _parts.LayerPressed += (block, id, what) => Ask("press", key: block.Key, item: id, part: what);
        _parts.LayerNamed += (block, id, name) => _orders.Send("fill", n => new SideOrder(n, "fill", Key: block.Key, Item: id, Value: name));
        _parts.LayerMoved += (block, id, to, where) =>
        {
            _orders.Send("move", n => new SideOrder(n, "move", Key: block.Key, Item: id, To: to, Where: where));
            _isAsked = true;
        };
        _parts.PersonPressed += (block, key, part) => Ask("press", key: block.Key, item: key, part: part);
        _parts.PersonFilled += (block, key, value) => _orders.Send("fill", n => new SideOrder(n, "fill", Key: block.Key, Item: key, Value: value));
        _parts.TilePressed += (block, tile, isByKeys) => PressTile(block, tile.Item.Key, null, isByKeys);
        _parts.TileTurned += (block, tile, at) => { if (tile.Item.Variants?.ElementAtOrDefault(at) is { } variant) Ask("turn", key: block.Key, item: tile.Item.Key, part: variant.Key); };
        _parts.TileOpening += ShowVariants;
        _parts.TileDragged += (block, tile, phase, at) => Drag(block, tile.Item, null, phase, at);

        _back = Head("arrow-left", T("Zurück", "Back"), () => Ask("back"));
        // Its icon is one of the editor's, and those are there with the first description.
        _close = Head("", T("Bereich schließen", "Close the area"), () => Ask("close"));
        _title.Use(TextBlock.FontSizeProperty, "Mat.FontSizeLg");
        var head = new Border { Height = 52, Padding = new Thickness(16, 0, 10, 0), BorderThickness = new Thickness(0, 0, 0, 1) }.Use(Border.BorderBrushProperty, "Mat.Border");
        Grid.SetColumn(_title, 1);
        Grid.SetColumn(_close, 2);
        head.Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { _back, _title, _close } };
        _scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(_scroll, 1);
        _column = new Border { Width = ColumnWidth, BorderThickness = new Thickness(0, 0, 1, 0), Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { head, _scroll } } }.Use(Border.BorderBrushProperty, "Mat.Border");
        var areas = new Border { Width = AreasWidth, BorderThickness = new Thickness(0, 0, 1, 0), Child = new ScrollViewer { Content = _areas, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } }.Use(Border.BorderBrushProperty, "Mat.Border");
        AutomationProperties.SetName(areas, T("Bereiche", "Areas"));
        _ghost = new Ghost(pictures);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { areas, _column } });
        Children.Add(_ghost);
        (ClipToBounds, IsVisible) = (true, false);
        this.Use(BackgroundProperty, "Mat.Surface");

        AddHandler(PointerPressedEvent, (_, _) => _isByKeys = false, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            _isByKeys = true;
            // What hangs on the pointer is let go before anything else.
            if (e.Key == Key.Escape && _dragging is { } tile) (e.Handled, _) = (true, Drop(tile));
        }, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnFilesOver);
        AddHandler(DragDrop.DragOverEvent, OnFilesOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => _parts.IsOver = false);
        AddHandler(DragDrop.DropEvent, OnFiles);
    }

    public MatPictures Pictures { get; }

    /// <summary>Something was done here and nothing is open: the keys belong to the design again, unless <see cref="HasKeys"/>.</summary>
    public event Action? Done;
    /// <summary>A flyout has opened: it needs the keys, and a press in the page closes it.</summary>
    public event Action? Opened;
    /// <summary>An order the page only carries out as the press of a person: it wants a colour from the screen.</summary>
    public event Action<SideOrder>? Taking;
    /// <summary>Files were dropped here.</summary>
    public event Action<IReadOnlyList<Avalonia.Platform.Storage.IStorageFile>>? Dropped;
    /// <summary>Where a place on the screen is in the page.</summary>
    public Func<PixelPoint, Point> PlaceInPage { get; set; } = at => new Point(at.X, at.Y);

    /// <summary>Somebody types here or goes through it with the keys, or something is open.</summary>
    public bool HasKeys => _variants is not null || MatChoiceBox.IsListOpen || _form?.View.HasKeys == true || IsKeyboardFocusWithin;
    /// <summary>Somebody types here.</summary>
    public bool IsTyping => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox text && this.IsVisualAncestorOf(text);
    public bool IsOpen => _variants is not null;

    /// <summary>For tests: what the page said last.</summary>
    internal EditorSide? Side => _side;
    /// <summary>For tests.</summary>
    internal MatFormView? Form => _form?.View;
    /// <summary>For tests: the variants that are open.</summary>
    internal TileGrid? Variants => _variants?.Grid;
    /// <summary>For tests.</summary>
    internal bool IsCarrying => _ghost.IsVisible;

    private static Button Head(string icon, string text, Action click)
    {
        var button = Ui.IconButton(icon, text, click);
        (button.Width, button.Height, button.MinHeight, button.Padding, button.Focusable) = (32, 32, 0, default, false);
        return button;
    }

    /// <summary>Another page: nothing is known of it yet.</summary>
    public void Clear()
    {
        Close();
        if (_dragging is { } tile) Drop(tile);
        _orders.Forget();
        (_side, _form, _isAsked, IsVisible) = (null, null, false, false);
        _shown.Clear();
        _body.Children.Clear();
        _areas.Children.Clear();
    }

    private void Ask(string what, string? id = null, string? key = null, string? item = null, string? part = null)
    {
        // The hand has left the field it typed in.
        if (!_isByKeys) LeaveFields();
        _orders.Send(what, n => new SideOrder(n, what, id, key, item, part));
        // The keys go back when the page has answered.
        _isAsked = true;
    }

    private void LeaveFields()
    {
        // A flyout gives the keys back to what had them before it.
        for (var round = 0; round < 3 && IsKeyboardFocusWithin; round++) TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
    }

    /// <summary>Something has been done. Whoever did it with the keys goes on from there, after the mouse the design has them.</summary>
    private void Finish()
    {
        if (!_isByKeys) LeaveFields();
        Done?.Invoke();
    }

    // ---------------------------------------------------------------------------------------- what the page says

    public void Show(EditorSide side)
    {
        if (!_orders.Take(side.N)) return;
        if (!side.Same) Arrange(side);
        else if (_side is null) return;
        if (_isAsked && _variants is null) Finish();
        _isAsked = false;
    }

    private void Arrange(EditorSide side)
    {
        var before = _side?.Panel;
        _side = side;
        (IsVisible, IsEnabled) = (true, !side.Off);
        ((MatIcon)_close.Content!).Icon = "panel-left-close";
        ShowAreas(side);
        var panel = side.Panel is { IsPage: false } own ? own : null;
        _column.IsVisible = panel is not null;
        if (panel is null)
        {
            Close();
            return;
        }
        (_title.Text, _back.IsVisible) = (panel.Title, panel.Back);
        _title.Margin = new Thickness(panel.Back ? 6 : 0, 0, 8, 0);
        if (panel.Form is { } form) ShowForm(panel, form);
        else
        {
            if (_form is not null) _body.Children.Clear();
            _form = null;
            _parts.Arrange(_body, _shown, panel.Blocks ?? []);
        }
        if (panel.Place != before?.Place) _scroll.Offset = default;
        // The motif that is open has gone, or is another one now.
        if (_variants is { } open)
        {
            if (TileOf(open.Block, open.Item) is { Variants: { Count: > 1 } variants } item) FillVariants(open.Grid, item, variants);
            else Close();
        }
    }

    private EditorTile? TileOf(string block, string item) => _side?.Panel?.Blocks?.FirstOrDefault(one => one?.Key == block)?.Items?.FirstOrDefault(one => one?.Key == item);

    private void ShowAreas(EditorSide side)
    {
        var wanted = side.Areas?.OfType<EditorArea>().ToList() ?? [];
        if (!_areas.Children.OfType<AreaButton>().Select(button => (button.Area.Id, button.Area.Label, button.Area.Icon)).SequenceEqual(wanted.Select(area => (area.Id, area.Label, area.Icon))))
        {
            _areas.Children.Clear();
            foreach (var area in wanted)
            {
                var button = new AreaButton(area);
                button.Click += (_, _) => Ask("area", area.Id);
                _areas.Children.Add(button);
            }
        }
        foreach (var (button, area) in _areas.Children.OfType<AreaButton>().Zip(wanted)) button.Show(area, area.Id == side.Current);
    }

    private void ShowForm(EditorPanel panel, EditorFields form)
    {
        List<MatField> fields = [.. (form.Fields ?? []).OfType<MatField>()];
        var mark = JsonSerializer.Serialize(fields);
        var drawn = new MatForm(panel.Id, "options", panel.Title ?? "", "", false, fields, []);
        var state = new MatFormState(panel.Id, form.Values ?? new Dictionary<string, JsonElement>(), form.Hidden ?? [], Off: form.Off);
        if (_form is { } open && open.Id == panel.Id)
        {
            if (open.Mark != mark)
            {
                open.View.Change(drawn);
                _form = open with { Mark = mark };
            }
            open.View.Show(state);
            return;
        }
        _shown.Clear();
        _body.Children.Clear();
        var view = new MatFormView(drawn, isInDialog: false, Pictures);
        view.Show(state);
        view.Filled += (key, value, isMoving) => _orders.Send("fill", n => new SideOrder(n, "fill", Key: key, Form: panel.Id, Value: value, Moving: isMoving), isMoving);
        view.KeysChanged += () => Done?.Invoke();
        view.Taking += key => _orders.Send("take", n =>
        {
            var order = new SideOrder(n, "take", Key: key, Form: panel.Id);
            Dispatcher.UIThread.Post(() => Taking?.Invoke(order));
            return order;
        });
        // A button, a tile or a switch that was pressed: the keys belong to the design again.
        view.AddHandler(Button.ClickEvent, (_, _) => _isAsked = true, handledEventsToo: true);
        _body.Children.Add(view);
        _form = (panel.Id, mark, view);
    }

    // ---------------------------------------------------------------------------------------- the variants of a motif

    private void ShowVariants(EditorBlock block, SideTile tile)
    {
        if (tile.Item.Variants is not { Count: > 1 } variants) return;
        Close();
        var item = tile.Item;
        var grid = new TileGrid(Pictures);
        grid.Pressed += (variant, isByKeys) =>
        {
            PressTile(block, item.Key, variant.Item.Key, isByKeys);
            Close();
        };
        grid.Dragged += (variant, phase, at) => Drag(block, variant.Item, item.Key, phase, at);
        FillVariants(grid, item, variants);
        var columns = Math.Clamp(variants.Count, 2, 4);
        var content = new StackPanel { Spacing = 10, Width = columns * 76 - 8, Children = { MatOptions.Words(item.Title ?? "", isStrong: true), grid } };
        var flyout = new Flyout { Content = new ScrollViewer { Content = content, MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.Closed += (_, _) =>
        {
            if (_variants?.Flyout == flyout) _variants = null;
            Finish();
        };
        _variants = (flyout, block.Key, item.Key, grid);
        Opened?.Invoke();
        flyout.ShowAt(tile);
    }

    private static void FillVariants(TileGrid grid, EditorTile item, IReadOnlyList<EditorVariant?> variants) =>
        grid.Show([.. variants.OfType<EditorVariant>().Select(variant => new EditorTile(variant.Key, $"{item.Title} – {variant.Title}", variant.Title, Picture: variant.Picture, Dark: variant.Dark))], TileLook.Paper, Math.Clamp(variants.Count, 2, 4), hasMore: false);

    /// <summary>Closes what is open, as somebody does who presses beside it.</summary>
    public void Close() => _variants?.Flyout.Hide();

    private void PressTile(EditorBlock block, string item, string? part, bool isByKeys)
    {
        _isByKeys = isByKeys;
        Ask("press", key: block.Key, item: item, part: part);
    }

    // ---------------------------------------------------------------------------------------- dragging

    private SideTile? _dragging;

    /// <param name="tile">What hangs on the pointer: a tile, or a variant <paramref name="of"/> one.</param>
    private void Drag(EditorBlock block, EditorTile tile, string? of, DragPhase phase, PixelPoint at)
    {
        var (item, part) = of is null ? (tile.Key, (string?)null) : (of, tile.Key);
        if (phase == DragPhase.Cancel) _orders.Send("drag", n => new SideOrder(n, "drag", Key: block.Key, Item: item, Phase: "cancel"));
        else
        {
            var place = PlaceInPage(at);
            _orders.Send("drag", n => new SideOrder(n, "drag", Key: block.Key, Item: item, Part: part, Phase: phase switch { DragPhase.Start => "start", DragPhase.Move => "move", _ => "end" }, X: Math.Round(place.X, 1), Y: Math.Round(place.Y, 1)), isMoving: phase == DragPhase.Move);
        }
        var isOver = phase is DragPhase.End or DragPhase.Cancel;
        // A flyout would lie over the design.
        if (_variants is { } open && open.Grid.FindAncestorOfType<FlyoutPresenter>() is { } presenter) presenter.Opacity = isOver ? 1 : 0;
        if (isOver)
        {
            (_dragging, _ghost.IsVisible, _isAsked) = (null, false, phase == DragPhase.End);
            if (phase == DragPhase.End) Close();
            return;
        }
        _dragging = (of is null ? _shown.Select(shown => shown.Grid).OfType<TileGrid>().SelectMany(grid => grid.Made) : _variants?.Grid.Made)?.FirstOrDefault(made => made.IsDragging);
        _ghost.Show(tile, SideParts.LookOf(block.Look), this.PointToClient(at));
    }

    private static bool Drop(SideTile tile)
    {
        tile.LetGo();
        return true;
    }

    /// <summary>What hangs on the pointer as long as it is over the column; over the design the page draws the same.</summary>
    private sealed class Ghost(MatPictures pictures) : Control
    {
        private EditorTile? _tile;
        private TileLook _look;
        private Point _at;

        public void Show(EditorTile tile, TileLook look, Point at)
        {
            (_tile, _look, _at, IsVisible, IsHitTestVisible) = (tile, look, at, true, false);
            InvalidateVisual();
        }

        protected override void OnInitialized()
        {
            base.OnInitialized();
            (IsVisible, IsHitTestVisible) = (false, false);
        }

        public override void Render(DrawingContext context)
        {
            if (_tile is null) return;
            IBrush Colour(string token) => this.TryFindResource(token, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Transparent;
            var width = _look == TileLook.Combo ? 144 : 84;
            var height = _look == TileLook.Combo ? 128 / Math.Max(0.3, _tile.Ratio > 0 ? _tile.Ratio : 1.5) + 16 : 84;
            var box = new Rect(_at.X - width / 2.0, _at.Y - height / 2, width, height);
            using var fade = context.PushOpacity(0.92);
            context.DrawRectangle(Colour("Mat.Surface"), new Pen(Colour("Mat.BorderStrong"), 1), box.Deflate(0.5), 8, 8);
            if (_look is TileLook.Combo or TileLook.Paper) context.DrawRectangle(new SolidColorBrush(Color.Parse(_tile.Dark ? "#4b5462" : "#f6f7f9")), null, box.Deflate(6), 6, 6);
            if (_tile.Picture is { } name) pictures.Draw(context, name, box.Deflate(12), Colour("Mat.Text"), grows: true);
        }
    }

    // ---------------------------------------------------------------------------------------- files

    private bool TakesFiles => _side is { Off: false, Panel.Blocks: { } blocks } && blocks.Any(block => block is { Kind: "drop", Off: false });

    private void OnFilesOver(object? sender, DragEventArgs e)
    {
        var fits = TakesFiles && e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = fits ? DragDropEffects.Copy : DragDropEffects.None;
        _parts.IsOver = fits;
        e.Handled = true;
    }

    private void OnFiles(object? sender, DragEventArgs e)
    {
        _parts.IsOver = false;
        e.Handled = true;
        if (!TakesFiles || e.DataTransfer.TryGetFiles() is not { } all) return;
        List<Avalonia.Platform.Storage.IStorageFile> files = [.. all.OfType<Avalonia.Platform.Storage.IStorageFile>()];
        if (files.Count > 0) Dropped?.Invoke(files);
    }

    // ---------------------------------------------------------------------------------------- an area

    /// <summary>An icon with its word below it.</summary>
    private sealed class AreaButton : ToggleButton
    {
        private readonly TextBlock _badge = new() { FontSize = 10, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _mark;

        public AreaButton(EditorArea area)
        {
            Area = area;
            this.Themed("MatRibbon.Toggle");
            (Height, Padding, Focusable, HorizontalAlignment, HorizontalContentAlignment, VerticalContentAlignment) = (62, new Thickness(2, 4), false, HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
            _badge.Use(TextBlock.ForegroundProperty, "Mat.Surface");
            _mark = new Border { MinWidth = 16, Height = 16, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 0), Child = _badge, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 6, 0) };
            var words = new TextBlock { Text = area.Label, FontSize = 11, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, LineHeight = 15, TextTrimming = TextTrimming.CharacterEllipsis };
            var content = new Panel { Children = { new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }, _mark } };
            var icon = area.Icon is { } name && OptionParts.HasIcon(name) ? name : "image";
            ((StackPanel)content.Children[0]).Children.AddRange([new MatIcon { Icon = icon, Size = 22, HorizontalAlignment = HorizontalAlignment.Center }, words]);
            Content = content;
        }

        protected override Type StyleKeyOverride => typeof(ToggleButton);
        public EditorArea Area { get; private set; }

        public void Show(EditorArea area, bool isCurrent)
        {
            Area = area;
            (IsChecked, IsVisible, _mark.IsVisible, _badge.Text) = (isCurrent, !area.Hidden, !string.IsNullOrEmpty(area.Badge), area.Badge);
            _mark.Use(Border.BackgroundProperty, area.Accent ? "Mat.Accent" : "Mat.Warning");
            this.Named(string.IsNullOrEmpty(area.Badge) ? area.Label ?? area.Id : $"{area.Label}, {area.Badge}");
            ToolTip.SetTip(this, area.Title == area.Label ? null : area.Title);
        }
    }
}
