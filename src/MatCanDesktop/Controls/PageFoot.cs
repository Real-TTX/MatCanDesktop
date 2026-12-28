using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using MatCanDesktop.Core.Editor;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>
/// What lies below the open design: its pages, the zoom, the snapping. The page describes it (<see cref="EditorFoot"/>, docs/HOST.md in MatCan, "The foot"), this draws it and sends what somebody does as an
/// order. A page from before that contract keeps its own foot, then this one stays away.
/// </summary>
internal sealed class PageFoot : Border
{
    public const double OpenHeight = 89, FoldedHeight = 48;
    /// <summary>Narrower than this the count goes, and then the slider.</summary>
    private const double RoomForCount = 620, RoomForSlider = 480;

    private readonly MatOrders _orders;
    private readonly PageStrip _strip;
    private readonly ScrollViewer _scroll;
    private readonly Button _fold, _smaller, _larger, _percent, _fit;
    private readonly ToggleButton _snap;
    private readonly TextBlock _count = MatOptions.Words("");
    private readonly MatValueSlider _slider = new() { Width = 120, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) };
    private EditorFoot? _foot;
    private (string Id, MatFreshMenu Menu)? _menu;
    private bool _isAsked, _isSilent, _isByKeys;

    public PageFoot(Func<FootOrder, bool> tell, MatPictures pictures)
    {
        _orders = new MatOrders((_, order) => tell((FootOrder)order));
        _strip = new PageStrip(pictures);
        _strip.Chosen += id => Ask("page", id: id);
        _strip.Moved += (id, to) => Ask("move", id: id, to: to);
        _strip.MenuAsked += id => Ask("menu", id: id);
        _strip.Added += () => Ask("add");
        _fold = Small("fold");
        _smaller = Small("step", by: -1);
        _larger = Small("step", by: 1);
        _fit = Small("fit");
        _percent = new Button { MinWidth = 58, Height = 30, MinHeight = 0, Padding = new Thickness(8, 0), Focusable = false, FontWeight = FontWeight.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Themed("MatButton.Ghost").Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
        _percent.Click += (_, _) => Ask("menu");
        _snap = MatOptions.IconToggle("", "");
        _snap.Click += (_, _) =>
        {
            // On or off is what the page says.
            _snap.IsChecked = _foot?.Snaps;
            Ask("snap");
        };
        _slider.Moved += isMoving =>
        {
            if (_foot?.Zoom is not { } zoom) return;
            var value = Math.Round(zoom.Min + _slider.Value * (zoom.Max - zoom.Min));
            _percent.Content = Percent(value);
            _orders.Send("zoom", n => new FootOrder(n, "zoom", Value: value), isMoving);
            _isAsked = !isMoving;
        };

        _scroll = new ScrollViewer { Content = _strip, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Stretch };
        // The wheel goes along the pages.
        _scroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Delta.X != 0 || _scroll.Extent.Width <= _scroll.Viewport.Width) return;
            _scroll.Offset = _scroll.Offset.WithX(Math.Clamp(_scroll.Offset.X - e.Delta.Y * 60, 0, _scroll.Extent.Width - _scroll.Viewport.Width));
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _count.Margin = new Thickness(0, 0, 12, 0);
        var zoomRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 48, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0), Children = { _count, _smaller, _slider, _larger, _percent, _fit, _snap } };
        AutomationProperties.SetName(zoomRow, "Zoom");
        (_fold.VerticalAlignment, _fold.Margin) = (VerticalAlignment.Center, new Thickness(8, 0, 4, 0));
        Grid.SetColumn(_scroll, 1);
        Grid.SetColumn(zoomRow, 2);
        Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { _fold, _scroll, zoomRow } };
        (Height, BorderThickness, IsVisible, ClipToBounds) = (OpenHeight, new Thickness(0, 1, 0, 0), false, true);
        this.Use(BackgroundProperty, "Mat.Surface").Use(BorderBrushProperty, "Mat.Border").Named(T("Seiten und Zoom", "Pages and zoom"));
        SizeChanged += (_, e) => (_count.IsVisible, _slider.IsVisible) = (e.NewSize.Width >= RoomForCount, e.NewSize.Width >= RoomForSlider);
        AddHandler(PointerPressedEvent, (_, _) => _isByKeys = false, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            _isByKeys = true;
            if (e.Key != Key.Escape || !_strip.IsMoving) return;
            e.Handled = true;
            _strip.LetGo();
        }, RoutingStrategies.Tunnel);

        Button Small(string what, int? by = null)
        {
            var button = MatOptions.IconButton("", "");
            button.Click += (_, _) => Ask(what, by: by);
            return button;
        }
    }

    /// <summary>Something was done here and nothing is open: the keys belong to the design again, unless <see cref="HasKeys"/>.</summary>
    public event Action? Done;
    /// <summary>A menu has opened: it needs the keys, and a press in the page closes it.</summary>
    public event Action? Opened;

    /// <summary>Somebody goes through the pages with the keys, or a menu is open.</summary>
    public bool HasKeys => _menu is not null || IsKeyboardFocusWithin;
    public bool IsOpen => _menu is not null;

    /// <summary>For tests: what the page said last.</summary>
    internal EditorFoot? Foot => _foot;
    /// <summary>For tests.</summary>
    internal PageStrip Strip => _strip;
    /// <summary>For tests.</summary>
    internal MatValueSlider Slider => _slider;
    /// <summary>For tests: what is in the menu that is open.</summary>
    internal IReadOnlyList<Control> Menu => _menu?.Menu.Entries ?? [];

    private static string Percent(double value) => $"{value:0} %";

    private void Ask(string what, string? id = null, int? to = null, int? by = null)
    {
        _orders.Send(what, n => new FootOrder(n, what, id, to, By: by));
        // The keys go back when the page has answered.
        _isAsked = true;
    }

    /// <summary>Another page: nothing is known of it yet.</summary>
    public void Clear()
    {
        Hide();
        _orders.Forget();
        _strip.Clear();
        (_foot, _isAsked, IsVisible) = (null, false, false);
    }

    public void Show(EditorFoot foot)
    {
        if (!_orders.Take(foot.N)) return;
        _foot = foot;
        (IsVisible, IsEnabled, Height) = (true, !foot.Off, foot.Folded ? FoldedHeight : OpenHeight);
        _scroll.IsVisible = !foot.Folded;
        var words = foot.Words;
        Describe(_fold, "chevrons-up-down", words?.Fold);
        Describe(_smaller, "zoom-out", words?.Smaller);
        Describe(_larger, "zoom-in", words?.Larger);
        Describe(_percent, null, words?.Choose);
        Describe(_fit, "scan", words?.Fit);
        Describe(_snap, "magnet", words?.Snap);
        _snap.IsChecked = foot.Snaps;
        _count.Text = foot.Count;
        if (foot.Zoom is { } zoom && !_slider.IsHeld)
        {
            _percent.Content = Percent(zoom.Value);
            _slider.Value = zoom.Max > zoom.Min ? Math.Clamp((zoom.Value - zoom.Min) / (zoom.Max - zoom.Min), 0, 1) : 0;
            _slider.Named(words?.Zoom ?? "");
            (_smaller.IsEnabled, _larger.IsEnabled) = (zoom.Value > zoom.Min, zoom.Value < zoom.Max);
        }
        _strip.Show(foot);
        ShowMenu(foot.Menu);
        if (_isAsked && _menu is null) Finish();
        _isAsked = false;
    }

    /// <summary>Something has been done. Whoever did it with the keys goes on from there, after the mouse the design has them.</summary>
    private void Finish()
    {
        // A menu gives the keys back to what had them before it.
        for (var round = 0; !_isByKeys && round < 3 && IsKeyboardFocusWithin; round++) TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
        Done?.Invoke();
    }

    private static void Describe(Button button, string? icon, string? words)
    {
        if (icon is not null) ((MatIcon)button.Content!).Icon = icon;
        button.Named(words ?? "");
        ToolTip.SetTip(button, words);
    }

    // ---------------------------------------------------------------------------------------- the menu

    private void ShowMenu(EditorFootMenu? menu)
    {
        if (menu is not { Id.Length: > 0, Items: { } items })
        {
            Hide();
            return;
        }
        // A menu that is open stays as it was.
        if (_menu?.Id == menu.Id) return;
        Hide();
        var fresh = new MatFreshMenu(() => OptionParts.Entries(items, at =>
        {
            _isSilent = true;
            _orders.Send("choose", n => new FootOrder(n, "choose", Id: menu.Id, At: at));
            _isAsked = true;
        })) { Placement = PlacementMode.Top };
        _isSilent = false;
        _menu = (menu.Id, fresh);
        fresh.Closed += (_, _) =>
        {
            if (_menu?.Menu != fresh) return;
            _menu = null;
            if (!_isSilent) _orders.Send("close", n => new FootOrder(n, "close", Id: menu.Id));
            Finish();
        };
        Opened?.Invoke();
        fresh.ShowAt(menu.Page is null ? _percent : _strip.ThumbOf(menu.Page) ?? (Control)_strip);
    }

    /// <summary>Closes what is open, as somebody does who presses beside it.</summary>
    public void Close() => _menu?.Menu.Hide();

    /// <summary>The page has closed it.</summary>
    private void Hide()
    {
        if (_menu is not { } open) return;
        _isSilent = true;
        open.Menu.Hide();
    }
}
