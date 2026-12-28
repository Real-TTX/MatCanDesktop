using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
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
/// The pages of the open design beside each other, and a place to add one. A press opens a page, a pull puts it somewhere else, the right button or the dots open its menu. One stop for the Tab key: the
/// arrows go through the pages, with Alt or Ctrl they move the page.
/// </summary>
internal sealed class PageStrip : Panel
{
    private const double Gap = 12, Side = 8, Top = 8;
    /// <summary>So far the pointer may shake before a page moves; a finger more.</summary>
    private const double Shake = 5, TouchShake = 10;

    private readonly MatPictures _pictures;
    private readonly List<PageThumb> _thumbs = [];
    private readonly Border _marker;
    private readonly AddPage _add;
    private readonly DispatcherTimer _scrolling = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private EditorFoot? _foot;
    private Hand? _hand;
    private string? _brought;

    private sealed record Hand(string Id, Point From, bool IsTouch, IPointer Pointer)
    {
        public bool IsMoving { get; set; }
        public Point At { get; set; }
        /// <summary>Before which page it would go, counted with itself.</summary>
        public int? Before { get; set; }
    }

    public PageStrip(MatPictures pictures)
    {
        _pictures = pictures;
        (Focusable, FocusAdorner, Background, ClipToBounds) = (true, null, Brushes.Transparent, false);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        AutomationProperties.SetName(this, T("Seiten", "Pages"));
        _marker = new Border { Width = 3, CornerRadius = new CornerRadius(2), IsVisible = false, IsHitTestVisible = false }.Use(Border.BackgroundProperty, "Mat.Accent");
        _add = new AddPage();
        _add.Click += (_, _) => Added?.Invoke();
        Children.AddRange([_marker, _add]);
        _scrolling.Tick += (_, _) => ScrollAlong();
    }

    /// <summary>A page is to be open.</summary>
    public event Action<string>? Chosen;
    /// <summary>A page gets another place, counted without itself.</summary>
    public event Action<string, int>? Moved;
    public event Action<string>? MenuAsked;
    public event Action? Added;

    /// <summary>For tests.</summary>
    internal IReadOnlyList<PageThumb> Thumbs => _thumbs;
    /// <summary>For tests.</summary>
    internal Button Add => _add;
    /// <summary>For tests: a page is held and moves.</summary>
    internal bool IsMoving => _hand?.IsMoving == true;

    internal void Choose(string id) => Chosen?.Invoke(id);

    public PageThumb? ThumbOf(string? id) => _thumbs.Find(one => one.Page.Id == id);

    public void Show(EditorFoot foot)
    {
        _foot = foot;
        var pages = foot.Pages?.OfType<EditorPage>().ToList() ?? [];
        // The page keeps its picture when another one is added before it.
        var old = _thumbs.ToDictionary(one => one.Page.Id, StringComparer.Ordinal);
        var next = new List<PageThumb>();
        foreach (var page in pages)
        {
            if (!old.Remove(page.Id, out var thumb))
            {
                thumb = new PageThumb(_pictures);
                thumb.MenuAsked += one => MenuAsked?.Invoke(one.Page.Id);
            }
            next.Add(thumb);
        }
        foreach (var gone in old.Values) Children.Remove(gone);
        _thumbs.Clear();
        _thumbs.AddRange(next);
        for (var at = 0; at < next.Count; at++)
        {
            var node = next[at];
            var now = Children.IndexOf(node);
            if (now == at) continue;
            if (now >= 0) Children.RemoveAt(now);
            Children.Insert(at, node);
        }
        if (_hand is { } hand && (foot.Off || !foot.Moves && hand.IsMoving || ThumbOf(hand.Id) is null)) Drop(isDone: false);
        (_add.IsVisible, _add.IsEnabled) = (foot.Add is not null, foot.Add is { Off: false });
        _add.Named(foot.Add?.Title ?? "");
        ToolTip.SetTip(_add, foot.Add?.Title);
        Draw(pages);
        InvalidateMeasure();
        // Another page is open: it is to be seen. Whoever scrolls on from there is left alone.
        if (_brought == foot.Current) return;
        _brought = foot.Current;
        Dispatcher.UIThread.Post(() => ThumbOf(_brought)?.BringIntoView(), DispatcherPriority.Loaded);
    }

    private void Draw(IReadOnlyList<EditorPage>? pages = null)
    {
        if (_foot is not { } foot) return;
        for (var at = 0; at < _thumbs.Count; at++)
        {
            var thumb = _thumbs[at];
            thumb.Show(pages?[at] ?? thumb.Page, foot.Ratio, foot.Current == (pages?[at] ?? thumb.Page).Id, foot.Words?.More ?? "", isRinged: IsFocused && _isByKeys, isHeld: _hand is { IsMoving: true } hand && hand.Id == thumb.Page.Id);
        }
    }

    public void Clear()
    {
        Drop(isDone: false);
        foreach (var thumb in _thumbs) Children.Remove(thumb);
        _thumbs.Clear();
        (_foot, _brought) = (null, null);
    }

    // ---------------------------------------------------------------------------------------- places

    protected override Size MeasureOverride(Size available)
    {
        var size = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (var child in Children) child.Measure(size);
        var width = 2 * Side + _thumbs.Sum(one => one.DesiredSize.Width + Gap) + (_add.IsVisible ? _add.DesiredSize.Width : -Gap);
        return new Size(Math.Max(0, width), Top + PageThumb.PictureHeight + PageThumb.LabelHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var x = Side;
        foreach (var thumb in _thumbs)
        {
            thumb.Arrange(new Rect(x, Top, thumb.DesiredSize.Width, thumb.DesiredSize.Height));
            x += thumb.DesiredSize.Width + Gap;
        }
        _add.Arrange(new Rect(x, Top, _add.DesiredSize.Width, _add.DesiredSize.Height));
        if (_hand?.Before is { } before) _marker.Arrange(new Rect(EdgeOf(before) - 1.5, Top, 3, PageThumb.PictureHeight));
        else _marker.Arrange(default);
        return final;
    }

    /// <summary>In the middle between two pages.</summary>
    private double EdgeOf(int before) => before < _thumbs.Count ? _thumbs[before].Bounds.X - Gap / 2 : _thumbs.Count == 0 ? Side : _thumbs[^1].Bounds.Right + Gap / 2;

    // ---------------------------------------------------------------------------------------- the pointer

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || (e.Source as Visual)?.FindAncestorOfType<PageThumb>(includeSelf: true) is not { } thumb) return;
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            MenuAsked?.Invoke(thumb.Page.Id);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        _isByKeys = false;
        var isTouch = e.Pointer.Type == PointerType.Touch;
        _hand = new Hand(thumb.Page.Id, point.Position, isTouch, e.Pointer) { At = point.Position };
        // A finger moves the strip.
        if (!isTouch) e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_hand is not { } hand || e.Pointer != hand.Pointer) return;
        hand.At = e.GetPosition(this);
        if (!hand.IsMoving)
        {
            if (Math.Abs(hand.At.X - hand.From.X) < (hand.IsTouch ? TouchShake : Shake)) return;
            if (_foot is not { Moves: true, Off: false } || e.Pointer.Captured != this)
            {
                if (hand.IsTouch) _hand = null;
                return;
            }
            hand.IsMoving = true;
            Draw();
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

    /// <summary>Lets go of what is held, as Esc does.</summary>
    public void LetGo()
    {
        if (_hand is not { } hand) return;
        Drop(isDone: false);
        hand.Pointer.Capture(null);
    }

    private void Drop(bool isDone)
    {
        if (_hand is not { } hand) return;
        _hand = null;
        _scrolling.Stop();
        _marker.IsVisible = false;
        Draw();
        if (!isDone) return;
        if (!hand.IsMoving) Chosen?.Invoke(hand.Id);
        else if (hand.Before is { } before) Moved?.Invoke(hand.Id, PlaceOf(IndexOf(hand.Id), before));
    }

    private int IndexOf(string id) => _thumbs.FindIndex(one => one.Page.Id == id);

    /// <summary>The place of a page when it goes before another one: it does not count itself.</summary>
    internal static int PlaceOf(int from, int before) => before > from ? before - 1 : before;

    private void ShowTarget(Hand hand)
    {
        var (before, from) = (0, IndexOf(hand.Id));
        while (before < _thumbs.Count && hand.At.X > _thumbs[before].Bounds.Center.X) before++;
        // Before itself or behind itself is where it is.
        hand.Before = PlaceOf(from, before) == from ? null : before;
        _marker.IsVisible = hand.Before is not null;
        InvalidateArrange();
    }

    /// <summary>A page that is held at the edge of the strip pulls it along.</summary>
    private void ScrollAlong()
    {
        if (_hand is not { IsMoving: true } hand || this.FindAncestorOfType<ScrollViewer>() is not { } scroll || this.TranslatePoint(hand.At, scroll) is not { } at) return;
        const double Edge = 32;
        var by = at.X < Edge ? -8 : at.X > scroll.Viewport.Width - Edge ? 8 : 0;
        var next = Math.Clamp(scroll.Offset.X + by, 0, Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width));
        if (next == scroll.Offset.X) return;
        hand.At = hand.At.WithX(hand.At.X + next - scroll.Offset.X);
        scroll.Offset = scroll.Offset.WithX(next);
        ShowTarget(hand);
    }

    // ---------------------------------------------------------------------------------------- the keys

    private bool _isByKeys;

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.Source != this) return;
        _isByKeys = true;
        Draw();
        ThumbOf(_foot?.Current)?.BringIntoView();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        if (e.Source != this) return;
        _isByKeys = false;
        Draw();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsFocused || _foot is not { Off: false, Current: { } current } foot || IndexOf(current) is not (>= 0 and var at)) return;
        if (e.Key == Key.Apps || e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift)
        {
            e.Handled = true;
            MenuAsked?.Invoke(current);
            return;
        }
        var isMove = e.KeyModifiers is KeyModifiers.Alt or KeyModifiers.Control or KeyModifiers.Meta;
        if (!isMove && e.KeyModifiers != KeyModifiers.None) return;
        var to = e.Key switch { Key.Left or Key.Up => at - 1, Key.Right or Key.Down => at + 1, Key.Home => 0, Key.End => _thumbs.Count - 1, _ => -2 };
        if (to == -2) return;
        e.Handled = true;
        if (to < 0 || to >= _thumbs.Count || to == at) return;
        if (!isMove) Chosen?.Invoke(_thumbs[to].Page.Id);
        else if (foot.Moves) Moved?.Invoke(current, to);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PageStrip strip) : ControlAutomationPeer(strip)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }

    /// <summary>A dashed square with a plus.</summary>
    private sealed class AddPage : Button
    {
        public AddPage()
        {
            this.Themed("MatButton.Ghost");
            (Width, Height, MinHeight, MinWidth, Padding, Focusable, BorderThickness, CornerRadius) = (PageThumb.PictureHeight, PageThumb.PictureHeight, 0, 0, default, false, default, new CornerRadius(6));
            Content = new MatIcon { Icon = "plus", Size = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsPointerOverProperty) InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var isOver = IsPointerOver && IsEnabled;
            var brush = this.TryFindResource(isOver ? "Mat.Accent" : "Mat.BorderStrong", ActualThemeVariant, out var found) && found is IBrush one ? one : Brushes.Gray;
            context.DrawRectangle(null, new Pen(brush, 1.5, new DashStyle([3, 2], 0)), new Rect(Bounds.Size).Deflate(0.75), 6, 6);
        }
    }
}

/// <summary>A page as a small picture with its number below it.</summary>
internal sealed class PageThumb : Decorator
{
    public const double PictureHeight = 56, LabelHeight = 20, MostWidth = 160, LeastWidth = 32;
    /// <summary>Whoever has not sent a picture for so long is not going to.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    private readonly MatPictures _pictures;
    private readonly Button _more;
    private double _ratio = 1.5;
    private bool _isCurrent, _isRinged, _isInView = true;
    /// <summary>The picture that is there, and the one that was asked for.</summary>
    private string? _drawn, _asked;
    private DateTime _askedAt;

    public PageThumb(MatPictures pictures)
    {
        _pictures = pictures;
        (ClipToBounds, Cursor) = (false, new Cursor(StandardCursorType.Hand));
        _more = Ui.IconButton("ellipsis", "", () => MenuAsked?.Invoke(this));
        (_more.Focusable, _more.MinHeight, _more.MinWidth, _more.Width, _more.Height, _more.Padding, _more.CornerRadius, _more.BorderThickness, _more.Opacity) = (false, 0, 0, 20, 20, default, new CornerRadius(5), new Thickness(1), 0);
        ((MatIcon)_more.Content!).Size = 13;
        _more.Use(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "Mat.Surface").Use(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty, "Mat.BorderStrong");
        Child = _more;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        EffectiveViewportChanged += (_, e) =>
        {
            // A page beside the view needs no picture: making one costs the page time.
            var isInView = e.EffectiveViewport.Inflate(200).Intersects(new Rect(Bounds.Size));
            if (isInView == _isInView) return;
            _isInView = isInView;
            InvalidateVisual();
        };
    }

    public EditorPage Page { get; private set; } = new("", null, null, null);
    /// <summary>For tests.</summary>
    internal Button More => _more;
    /// <summary>For tests: the picture that is seen.</summary>
    internal string? Drawn => _drawn;

    public event Action<PageThumb>? MenuAsked;

    public void Show(EditorPage page, double ratio, bool isCurrent, string more, bool isRinged, bool isHeld)
    {
        Opacity = isHeld ? 0.45 : 1;
        if (Page == page && _ratio == ratio && _isCurrent == isCurrent && _isRinged == isRinged && AutomationProperties.GetName(_more) == more) return;
        if (_ratio != ratio) InvalidateMeasure();
        (Page, _ratio, _isCurrent, _isRinged) = (page, ratio, isCurrent, isRinged);
        this.Named(page.Title ?? page.Label ?? "");
        AutomationProperties.SetItemStatus(this, isCurrent ? T("offen", "open") : "");
        ToolTip.SetTip(this, page.Title);
        _more.Named(more);
        ToolTip.SetTip(_more, more);
        InvalidateVisual();
    }

    private double PictureWidth => Math.Clamp(PictureHeight * (_ratio > 0 ? _ratio : 1.5), LeastWidth, MostWidth);

    protected override Size MeasureOverride(Size available)
    {
        _more.Measure(new Size(20, 20));
        return new Size(PictureWidth, PictureHeight + LabelHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _more.Arrange(new Rect(final.Width - 23, 3, 20, 20));
        return final;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsPointerOverProperty) return;
        _more.Opacity = IsPointerOver ? 1 : 0;
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _pictures.Came += OnCame;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _pictures.Came -= OnCame;
    }

    private void OnCame(string name)
    {
        if (name != _asked) return;
        (_drawn, _asked) = (name, null);
        InvalidateVisual();
    }

    private IBrush Colour(string token) => this.TryFindResource(token, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Transparent;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var box = new Rect(0, 0, Bounds.Width, PictureHeight);
        var isOver = IsPointerOver;
        // All of it can be pressed.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.DrawRectangle(Brushes.White, null, box, 6, 6);
        var inside = box.Deflate(2);
        using (context.PushClip(new RoundedRect(inside, 4)))
        {
            // While somebody drags something the page is another one all the time: the last picture stays until the next one is there, and there is only one on its way.
            if (_isInView && Page.Picture is { } name && name != _drawn && (_asked is null || DateTime.UtcNow - _askedAt > Patience))
            {
                (_asked, _askedAt) = (name, DateTime.UtcNow);
                if (_pictures.Draw(context, name, default, null)) (_drawn, _asked) = (name, null);
            }
            if (_drawn is { } drawn) _pictures.Draw(context, drawn, inside, null, grows: true);
        }
        var (line, width) = _isCurrent ? ("Mat.Accent", 2.0) : isOver ? ("Mat.BorderStrong", 2.0) : ("Mat.BorderStrong", 1.0);
        context.DrawRectangle(null, new Pen(Colour(line), width), box.Deflate(width / 2), 6, 6);
        if (_isRinged && _isCurrent) context.DrawRectangle(null, new Pen(Colour("Mat.AccentSoft"), 3), box.Inflate(2.5), 8, 8);
        var words = new FormattedText(Page.Label ?? "", MatLanguage.Culture, FlowDirection.LeftToRight, new Typeface(Avalonia.Controls.Documents.TextElement.GetFontFamily(this), FontStyle.Normal, _isCurrent ? FontWeight.SemiBold : FontWeight.Normal), 11, Colour(_isCurrent ? "Mat.AccentText" : "Mat.TextMuted"))
        {
            MaxTextWidth = Math.Max(1, Math.Max(Bounds.Width, 1)), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
        };
        context.DrawText(words, new Point(0, PictureHeight + 3));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PageThumb thumb) : ControlAutomationPeer(thumb), IInvokeProvider
    {
        public void Invoke() => (thumb.Parent as PageStrip)?.Choose(thumb.Page.Id);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
