using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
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
/// What lies on the page, the front one first, groups with what is in them below. A press chooses, a pull puts a layer somewhere else, a double click names it. There may be hundreds, so only the rows in view
/// are there. One stop for the Tab key: the arrows go through it, with Alt they move the layer, left and right close and open a group, F2 names it.
/// </summary>
internal sealed class LayerList : Panel
{
    public const double RowHeight = 38, Indent = 16;
    /// <summary>So far beside the view the rows are there already.</summary>
    private const double Ahead = 200;
    /// <summary>So far the pointer may shake before a row moves; a finger more.</summary>
    private const double Shake = 5, TouchShake = 10;

    private readonly Dictionary<string, LayerRow> _made = new(StringComparer.Ordinal);
    private readonly Stack<LayerRow> _spare = new();
    private readonly Border _line, _frame;
    private readonly DispatcherTimer _scrolling = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private IReadOnlyList<EditorLayer> _layers = [];
    private bool _isOff;
    private Rect? _view;
    private (int First, int Last) _shown = (0, -1);
    private Hand? _hand;
    private (string Id, MatTextField Box)? _naming;
    /// <summary>Where the keys are.</summary>
    private string? _at;

    /// <summary>A row somebody holds.</summary>
    private sealed record Hand(string Id, Point From, bool IsMore, bool IsTouch, IPointer Pointer)
    {
        public bool IsMoving { get; set; }
        /// <summary>In the list, when it was there last.</summary>
        public Point At { get; set; }
        public (string Id, string Where)? To { get; set; }
    }

    public LayerList()
    {
        (Focusable, FocusAdorner, Background, ClipToBounds) = (true, null, Brushes.Transparent, false);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        _line = new Border { Height = 2, CornerRadius = new CornerRadius(1), IsVisible = false, IsHitTestVisible = false, ZIndex = 2 }.Use(Border.BackgroundProperty, "Mat.Accent");
        _frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), IsVisible = false, IsHitTestVisible = false, ZIndex = 2 }.Use(Border.BorderBrushProperty, "Mat.Accent");
        Children.AddRange([_line, _frame]);
        _scrolling.Tick += (_, _) => ScrollAlong();
        EffectiveViewportChanged += (_, e) =>
        {
            _view = e.EffectiveViewport;
            if (RowsIn(_view.Value) != _shown) InvalidateMeasure();
        };
    }

    /// <summary>For tests.</summary>
    internal IReadOnlyList<EditorLayer> Layers => _layers;
    /// <summary>For tests.</summary>
    internal IEnumerable<LayerRow> Made => _made.Values;
    /// <summary>For tests: where what is held would go.</summary>
    internal (string Id, string Where)? Target => _hand?.To;

    /// <summary>pick, more (choose it too), eye, lock, fold, up, down.</summary>
    public event Action<string, string>? Asked;
    /// <summary>A layer goes above or below another one, or into it.</summary>
    public event Action<string, string, string>? Moved;
    public event Action<string, string>? Renamed;
    /// <summary>A field is there that needs the keys; null when it has gone.</summary>
    public event Action<Control?>? Typing;

    public void Show(IReadOnlyList<EditorLayer> layers, bool isOff)
    {
        var isOther = _layers.Count != layers.Count;
        (_layers, _isOff) = (layers, isOff);
        // What has gone cannot be held or named any more.
        if (_hand is { } hand && (isOff || IndexOf(hand.Id) < 0)) Drop(isDone: false);
        if (_naming is { } naming && (isOff || IndexOf(naming.Id) < 0)) EndNaming(isDone: false);
        if (_at is not null && IndexOf(_at) < 0) _at = null;
        if (isOther) InvalidateMeasure();
        Arrange();
    }

    private int IndexOf(string id)
    {
        for (var at = 0; at < _layers.Count; at++) if (_layers[at].Id == id) return at;
        return -1;
    }

    // ---------------------------------------------------------------------------------------- the rows in view

    private (int First, int Last) RowsIn(Rect view)
    {
        if (_layers.Count == 0) return (0, -1);
        int RowAt(double y) => Math.Clamp((int)Math.Floor(y / RowHeight), 0, _layers.Count - 1);
        return (RowAt(view.Top - Ahead), RowAt(view.Bottom + Ahead));
    }

    /// <summary>Makes the rows that are in view and gives each its layer.</summary>
    private void Arrange()
    {
        // Nobody has said yet what is in view: a screen of them.
        _shown = RowsIn(_view is { Height: > 0 } view ? view : new Rect(0, 0, 300, 700));
        var wanted = new Dictionary<string, EditorLayer>(StringComparer.Ordinal);
        for (var at = _shown.First; at <= _shown.Last; at++) wanted[_layers[at].Id] = _layers[at];
        foreach (var id in new[] { _hand?.Id, _naming?.Id }) if (id is not null && IndexOf(id) is >= 0 and var held) wanted[id] = _layers[held];
        foreach (var (id, row) in _made.ToList())
        {
            if (wanted.ContainsKey(id)) continue;
            _made.Remove(id);
            row.IsVisible = false;
            _spare.Push(row);
        }
        foreach (var (id, layer) in wanted)
        {
            if (!_made.TryGetValue(id, out var row))
            {
                if (!_spare.TryPop(out row)) Children.Add(row = new LayerRow((one, what) => Asked?.Invoke(one, what)));
                _made[id] = row;
                row.IsVisible = true;
            }
            row.Show(layer, _isOff, isRinged: id == _at && IsFocused && _isByKeys, isHeld: _hand is { IsMoving: true } hand && hand.Id == id);
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        Arrange();
        var width = double.IsInfinity(available.Width) ? 300 : available.Width;
        foreach (var row in _made.Values) row.Measure(new Size(width, RowHeight - 2));
        _line.Measure(new Size(width, 2));
        _frame.Measure(new Size(width, RowHeight));
        _naming?.Box.Measure(new Size(width, RowHeight));
        return new Size(width, _layers.Count * RowHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var at = 0; at < _layers.Count; at++) if (_made.TryGetValue(_layers[at].Id, out var row)) row.Arrange(new Rect(0, at * RowHeight, final.Width, RowHeight - 2));
        if (_naming is { } naming && IndexOf(naming.Id) is >= 0 and var named)
        {
            var left = LayerRow.NameAt(_layers[named].Depth) - 8;
            naming.Box.Arrange(new Rect(left, named * RowHeight + 2, Math.Max(80, final.Width - left - 2), RowHeight - 6));
        }
        if (_hand?.To is { } to && IndexOf(to.Id) is >= 0 and var target)
        {
            var left = 2 + _layers[target].Depth * Indent;
            _frame.Arrange(new Rect(0, target * RowHeight - 1, final.Width, RowHeight));
            // Behind a group that is open means behind all that is in it.
            var line = to.Where == "above" ? target : EndOf(target) + 1;
            _line.Arrange(new Rect(left, Math.Max(0, line * RowHeight - 2), Math.Max(0, final.Width - left), 2));
        }
        return final;
    }

    /// <summary>The last row of what is in a group, or the row itself.</summary>
    private int EndOf(int at)
    {
        var end = at;
        while (end + 1 < _layers.Count && _layers[end + 1].Depth > _layers[at].Depth) end++;
        return end;
    }

    // ---------------------------------------------------------------------------------------- the pointer

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        // The buttons of a row take their own clicks, and so does the field of a name.
        if (e.Handled || !point.Properties.IsLeftButtonPressed || (e.Source as Visual)?.FindAncestorOfType<LayerRow>(includeSelf: true) is not { Layer: { } layer } row) return;
        var isTouch = e.Pointer.Type == PointerType.Touch;
        e.Handled = true;
        (_at, _isByKeys) = (layer.Id, false);
        var isMore = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (e.ClickCount >= 2 && !isMore && !_isOff && row.IsName(e.GetPosition(row)))
        {
            NameLayer(layer.Id);
            return;
        }
        _hand = new Hand(layer.Id, point.Position, isMore, isTouch, e.Pointer) { At = point.Position };
        // A finger moves the panel, unless it is on the dots.
        if (!isTouch || row.IsGrip(e.GetPosition(row))) e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_hand is not { } hand || e.Pointer != hand.Pointer) return;
        hand.At = e.GetPosition(this);
        if (!hand.IsMoving)
        {
            if (Math.Abs(hand.At.Y - hand.From.Y) < (hand.IsTouch ? TouchShake : Shake)) return;
            if (_isOff || e.Pointer.Captured != this)
            {
                // Nothing can be moved, or the finger moves the panel: it was no press either.
                _hand = null;
                return;
            }
            hand.IsMoving = true;
            _scrolling.Start();
        }
        ShowTarget(hand);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_hand is not { } hand || e.Pointer != hand.Pointer) return;
        Drop(isDone: true);
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Drop(isDone: false);
    }

    private void Drop(bool isDone)
    {
        if (_hand is not { } hand) return;
        _hand = null;
        _scrolling.Stop();
        _line.IsVisible = _frame.IsVisible = false;
        Arrange();
        if (!isDone) return;
        if (!hand.IsMoving) Asked?.Invoke(hand.Id, hand.IsMore ? "more" : "pick");
        else if (hand.To is { } to) Moved?.Invoke(hand.Id, to.Id, to.Where);
    }

    private void ShowTarget(Hand hand)
    {
        hand.To = PlaceAt(_layers, IndexOf(hand.Id), hand.At.Y / RowHeight) is { } to ? (_layers[to.At].Id, to.Where) : null;
        (_line.IsVisible, _frame.IsVisible) = (hand.To is { Where: not "into" }, hand.To is { Where: "into" });
        Arrange();
        InvalidateArrange();
    }

    /// <summary>A layer that is held at the edge of the panel pulls it along.</summary>
    internal void ScrollAlong()
    {
        if (_hand is not { IsMoving: true } hand || this.FindAncestorOfType<ScrollViewer>() is not { } scroll || this.TranslatePoint(hand.At, scroll) is not { } at) return;
        const double Edge = 28;
        var by = at.Y < Edge ? -8 : at.Y > scroll.Viewport.Height - Edge ? 8 : 0;
        var next = Math.Clamp(scroll.Offset.Y + by, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        if (next == scroll.Offset.Y) return;
        hand.At = hand.At.WithY(hand.At.Y + next - scroll.Offset.Y);
        scroll.Offset = scroll.Offset.WithY(next);
        ShowTarget(hand);
    }

    /// <summary>Where a layer would come to lie.</summary>
    /// <param name="from">The one that is held; what is in it comes along.</param>
    /// <param name="y">In rows: 2.5 is the middle of the third one.</param>
    /// <returns>Null where it is now, or where there is no other one.</returns>
    internal static (int At, string Where)? PlaceAt(IReadOnlyList<EditorLayer> layers, int from, double y)
    {
        if (from < 0) return null;
        var to = from;
        while (to + 1 < layers.Count && layers[to + 1].Depth > layers[from].Depth) to++;
        if (y >= layers.Count)
        {
            // Below all of them: behind everything, out of every group.
            var last = layers.Count - 1;
            while (last > 0 && layers[last].Depth > 0) last--;
            return last == from ? null : (last, "below");
        }
        var at = Math.Max(0, (int)Math.Floor(y));
        if (at >= from && at <= to) return null;
        var part = y - at;
        if (layers[at].Open is { } isOpen && part > 0.28 && (part < 0.72 || isOpen)) return (at, "into");
        return (at, part < 0.5 ? "above" : "below");
    }

    // ---------------------------------------------------------------------------------------- the name

    private void NameLayer(string id)
    {
        EndNaming(isDone: true);
        if (_isOff || IndexOf(id) is not (>= 0 and var at)) return;
        var box = new MatTextField(T("Name der Ebene", "Name of the layer"), 80) { Text = _layers[at].Title, MinHeight = 0, Padding = new Thickness(7, 0), VerticalContentAlignment = VerticalAlignment.Center, ZIndex = 1 };
        _naming = (id, box);
        box.LostFocus += (_, _) => EndNaming(isDone: true);
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            EndNaming(isDone: e.Key == Key.Enter);
        }, RoutingStrategies.Tunnel);
        Children.Add(box);
        InvalidateMeasure();
        UpdateLayout();
        Typing?.Invoke(box);
        box.SelectAll();
    }

    private void EndNaming(bool isDone)
    {
        if (_naming is not { } naming) return;
        // It loses the keys when it goes, and that ends it too.
        _naming = null;
        var name = naming.Box.Text?.Trim() ?? "";
        var hadKeys = naming.Box.IsFocused && IsFocusVisible(naming.Box);
        Children.Remove(naming.Box);
        if (hadKeys) Focus();
        if (isDone && IndexOf(naming.Id) is >= 0 and var at && name != _layers[at].Title) Renamed?.Invoke(naming.Id, name);
        Typing?.Invoke(null);
    }

    /// <summary>It was opened with F2: the list goes on with the keys.</summary>
    private bool IsFocusVisible(MatTextField box) => _isByKeys && box.IsVisible;

    // ---------------------------------------------------------------------------------------- the keys

    private bool _isByKeys;

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.Source != this) return;
        _isByKeys = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        if (_isByKeys) _at ??= _layers.FirstOrDefault(layer => layer.Selected)?.Id ?? _layers.FirstOrDefault()?.Id;
        Arrange();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        if (e.Source == this) Arrange();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsFocused || _layers.Count == 0) return;
        var at = Math.Max(0, IndexOf(_at ?? ""));
        var layer = _layers[at];
        var isMove = e.KeyModifiers is KeyModifiers.Alt or KeyModifiers.Control or KeyModifiers.Meta;
        if (e.KeyModifiers != KeyModifiers.None && !isMove && e.KeyModifiers != KeyModifiers.Shift) return;
        switch (e.Key)
        {
            case Key.Up or Key.Down when isMove:
                if (!_isOff) Ask(layer.Id, e.Key == Key.Up ? "up" : "down");
                break;
            case Key.Up or Key.Down or Key.Home or Key.End when !isMove:
                var next = e.Key switch { Key.Up => at - 1, Key.Down => at + 1, Key.Home => 0, _ => _layers.Count - 1 };
                if (next >= 0 && next < _layers.Count) Ask(_layers[next].Id, e.KeyModifiers == KeyModifiers.Shift ? "more" : "pick");
                break;
            case Key.Left when !isMove && layer.Open == true:
            case Key.Right when !isMove && layer.Open == false:
                Ask(layer.Id, "fold");
                break;
            case Key.Enter or Key.Space when !isMove:
                Ask(layer.Id, "pick");
                break;
            case Key.F2 when !isMove:
                _isByKeys = true;
                NameLayer(layer.Id);
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void Ask(string id, string what)
    {
        _at = id;
        _isByKeys = true;
        Arrange();
        if (IndexOf(id) is >= 0 and var at) this.BringIntoView(new Rect(0, at * RowHeight, Bounds.Width, RowHeight));
        Asked?.Invoke(id, what);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(LayerList list) : ControlAutomationPeer(list)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}

/// <summary>What one sees of a layer. The list gives a row another layer when it moves.</summary>
internal sealed class LayerRow : Border
{
    private const double Grip = 20, Fold = 20, Icon = 22;

    private readonly Border _room = new();
    private readonly MatIcon _grip = new() { Icon = "grip-vertical", Size = 14, Width = Grip }, _icon = new() { Size = 16, Width = Icon };
    private readonly Button _fold, _eye, _lock;
    private readonly TextBlock _name = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(6, 0, 4, 0) };
    private bool _isRinged, _isOff;

    public LayerRow(Action<string, string> act)
    {
        (CornerRadius, BorderThickness, Background) = (new CornerRadius(8), new Thickness(1), Brushes.Transparent);
        Cursor = new Cursor(StandardCursorType.Hand);
        _grip.Use(MatIcon.ForegroundProperty, "Mat.TextFaint");
        _icon.Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
        _name.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        _fold = Small(Fold, 15, "fold");
        _eye = Small(30, 16, "eye");
        _lock = Small(30, 16, "lock");
        Control[] parts = [_room, _grip, _fold, _icon, _name, _eye, _lock];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,20,Auto,*,Auto,Auto") };
        for (var i = 0; i < parts.Length; i++) Grid.SetColumn(parts[i], i);
        grid.Children.AddRange(parts);
        Child = grid;

        Button Small(double width, double size, string what)
        {
            var button = Ui.IconButton("", "", () => { if (Layer is { } layer) act(layer.Id, what); });
            (button.Focusable, button.MinHeight, button.MinWidth, button.Width, button.Height, button.Padding, button.CornerRadius) = (false, 0, 0, width, 30, default, new CornerRadius(6));
            ((MatIcon)button.Content!).Size = size;
            return button;
        }
    }

    public EditorLayer? Layer { get; private set; }

    /// <summary>Where the name begins.</summary>
    public static double NameAt(int depth) => 1 + depth * LayerList.Indent + Grip + Fold + Icon + 6;

    public bool IsName(Point at) => new Rect(_name.Bounds.Size).Contains(this.TranslatePoint(at, _name) ?? new Point(-1, -1));
    public bool IsGrip(Point at) => (this.TranslatePoint(at, _grip) ?? new Point(-1, 0)).X is >= 0 and <= Grip + 6;

    public void Show(EditorLayer layer, bool isOff, bool isRinged, bool isHeld)
    {
        var before = Layer;
        (Layer, _isRinged, _isOff, Opacity) = (layer, isRinged, isOff, isHeld ? 0.5 : 1);
        Colour();
        if (before == layer && _grip.IsVisible == !isOff) return;
        _room.Width = layer.Depth * LayerList.Indent;
        // Hidden, not gone: the names stay below each other.
        (_grip.IsVisible, _grip.Opacity) = (!isOff, 1);
        _fold.IsVisible = layer.Open is not null;
        Set(_fold, layer.Open == true ? "chevron-down" : "chevron-right", layer.Open == true ? T("Einklappen", "Close") : T("Aufklappen", "Open"));
        _icon.Icon = layer.Icon is { } icon && OptionParts.HasIcon(icon) ? icon : "shapes";
        (_name.Text, _name.FontWeight) = (layer.Title, layer.Open is null ? FontWeight.Normal : FontWeight.SemiBold);
        ToolTip.SetTip(_name, layer.Title);
        _name.Opacity = _icon.Opacity = layer.Dim ? 0.45 : 1;
        Set(_eye, layer.Hidden ? "eye-off" : "eye", layer.Hidden ? T("Einblenden", "Show") : T("Ausblenden", "Hide"));
        Set(_lock, layer.Locked ? "lock" : "lock-open", layer.Locked ? T("Entsperren", "Unlock") : T("Sperren", "Lock"));
        _eye.IsEnabled = _lock.IsEnabled = !isOff;
        this.Named(layer.Title ?? "");
        AutomationProperties.SetItemStatus(this, layer.Selected ? T("gewählt", "chosen") : "");
    }

    private void Set(Button button, string icon, string words)
    {
        ((MatIcon)button.Content!).Icon = icon;
        button.Named($"{words}: {Layer?.Title}");
        ToolTip.SetTip(button, words);
    }

    /// <summary>What can be done stands out only at the row one is on; what is not as usual always.</summary>
    private void Colour()
    {
        if (Layer is not { } layer) return;
        this.Use(BackgroundProperty, layer.Selected ? "Mat.AccentSoft" : IsPointerOver ? "Mat.Surface2" : "Mat.Surface");
        this.Use(BorderBrushProperty, layer.Selected || _isRinged ? "Mat.Accent" : IsPointerOver ? "Mat.Surface2" : "Mat.Surface");
        BorderThickness = new Thickness(_isRinged ? 2 : 1);
        // A border that is thicker must not push what is in it.
        Padding = new Thickness(_isRinged ? 0 : 1);
        ((MatIcon)_eye.Content!).Use(MatIcon.ForegroundProperty, layer.Hidden ? "Mat.AccentText" : "Mat.TextFaint");
        ((MatIcon)_lock.Content!).Use(MatIcon.ForegroundProperty, layer.Locked ? "Mat.AccentText" : "Mat.TextFaint");
        ((MatIcon)_fold.Content!).Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty) Colour();
    }
}
