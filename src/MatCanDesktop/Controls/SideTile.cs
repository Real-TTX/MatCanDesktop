using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MatCanDesktop.Core.Editor;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>How the tiles of a grid look (docs/HOST.md in MatCan, "The column"), and how high one is.</summary>
internal enum TileLook { Paper, Icon, Media, Template, Combo, Row, Sample }

/// <summary>Where something that is dragged is now.</summary>
internal enum DragPhase { Start, Move, End, Cancel }

/// <summary>
/// One thing of the column: press it, or drag it out over the design. The grid (<see cref="TileGrid"/>) makes only those that are in view and gives them something else when they have left it. It draws
/// itself: there may be sixty of them.
/// </summary>
internal sealed class SideTile : Control
{
    /// <summary>A hand trembles; a finger more.</summary>
    private const double MouseSlack = 6, TouchSlack = 10;
    private const double Dots = 24, MostDots = 5;

    private readonly MatPictures _pictures;
    private EditorTile _item = new("");
    private Point? _pressed;
    private bool _isDragging, _isRinged;
    /// <summary>Where the words below the picture stand that lead somewhere, as they were drawn last.</summary>
    private readonly List<(Rect At, string Key)> _links = [];
    private string? _overLink;

    public SideTile(MatPictures pictures)
    {
        _pictures = pictures;
        (Focusable, FocusAdorner, ClipToBounds) = (true, null, false);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public TileLook Look { get; private set; }
    public EditorTile Item => _item;
    public bool IsDragging => _isDragging;

    /// <summary>Somebody wants it; true with the keyboard.</summary>
    public event Action<SideTile, bool>? Pressed;
    /// <summary>One of the dots below it.</summary>
    public event Action<SideTile, int>? Turned;
    /// <summary>The dots, or the right mouse button: all of its variants.</summary>
    public event Action<SideTile>? Opening;
    /// <summary>One of the words below it that lead somewhere.</summary>
    public event Action<SideTile, string>? Linked;
    public event Action<SideTile, DragPhase, PixelPoint>? Dragged;

    public void Show(EditorTile item, TileLook look)
    {
        if (_item == item && Look == look) return;
        (_item, Look) = (item, look);
        IsEnabled = !item.Off && !item.Busy;
        Cursor = item.Off || item.Busy ? null : Hand;
        AutomationProperties.SetName(this, item.Title ?? item.Label ?? "");
        AutomationProperties.SetHelpText(this, item.Variants is { Count: > 1 } all ? F("{0} Varianten", "{0} variants", all.Count) : "");
        ToolTip.SetTip(this, look is TileLook.Row or TileLook.Sample || item.Title == item.Label ? null : item.Title);
        InvalidateVisual();
    }

    private static readonly Cursor Hand = new(StandardCursorType.Hand);

    // ---------------------------------------------------------------------------------------- its measures

    public static double GapOf(TileLook look) => look switch { TileLook.Icon => 4, TileLook.Template => 12, _ => 8 };

    private static bool HasMore(EditorTile item) => item.Links is { Count: > 0 } || !string.IsNullOrEmpty(item.Detail);
    /// <summary>The words below the picture: what it is, and where it is from.</summary>
    private static double LabelOf(EditorTile item, TileLook look) => (string.IsNullOrEmpty(item.Label) ? 0 : 18) + (look == TileLook.Media && HasMore(item) ? 16 : 0);

    public static double HeightOf(EditorTile item, TileLook look, double width) => look switch
    {
        TileLook.Icon => width,
        TileLook.Template => Math.Round(width * 3 / 4) + 40 + (item.Variants is { Count: > 1 } ? 20 : 0),
        TileLook.Combo => Math.Max(58, Math.Round((width - 16) / (item.Ratio > 0 ? item.Ratio : 1.5)) + 16),
        TileLook.Row => Math.Max(52, Math.Round(item.Height * 1.4) + 24),
        TileLook.Sample => 72,
        _ => width + LabelOf(item, look) + (item.Variants is { Count: > 1 } ? Dots : 0),
    };

    /// <summary>Where the picture stands.</summary>
    private Rect Box => Look switch
    {
        TileLook.Template => new Rect(0, 0, Bounds.Width, Math.Round(Bounds.Width * 3 / 4)),
        TileLook.Combo or TileLook.Row or TileLook.Sample => new Rect(Bounds.Size),
        _ => new Rect(0, 0, Bounds.Width, Bounds.Width),
    };

    /// <summary>The dots begin here; null without any.</summary>
    private double? DotsAt => _item.Variants is not { Count: > 1 } ? null : Look switch
    {
        TileLook.Template => Box.Bottom + 38,
        TileLook.Paper or TileLook.Media => Box.Bottom + LabelOf(_item, Look),
        _ => null,
    };

    // ---------------------------------------------------------------------------------------- drawing

    private IBrush Colour(string token) => this.TryFindResource(token, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Transparent;
    private double Number(string token, double otherwise) => this.TryFindResource(token, ActualThemeVariant, out var found) && found is double number ? number : otherwise;
    /// <summary>What is printed is drawn on light paper in both looks (designer.css).</summary>
    private static readonly IBrush Paper = new SolidColorBrush(Color.Parse("#f6f7f9")), PaperOver = Brushes.White, DarkPaper = new SolidColorBrush(Color.Parse("#4b5462"));

    public override void Render(DrawingContext context)
    {
        var box = Box;
        var isOver = IsPointerOver && IsEnabled;
        using var dim = context.PushOpacity(IsEnabled ? 1 : 0.5);
        var ground = Look switch
        {
            TileLook.Paper or TileLook.Combo => _item.Dark ? DarkPaper : isOver ? PaperOver : Paper,
            TileLook.Icon => Colour(isOver ? "Mat.Surface3" : "Mat.Surface2"),
            TileLook.Row or TileLook.Sample => Colour(isOver ? "Mat.Surface2" : "Mat.Surface"),
            _ => _item.Dark ? DarkPaper : Colour("Mat.Surface2"),
        };
        var line = Look == TileLook.Icon && !isOver && !_isRinged ? null : new Pen(Colour(_isRinged || isOver && Look is not (TileLook.Row or TileLook.Sample) ? "Mat.Accent" : isOver ? "Mat.BorderStrong" : "Mat.Border"), _isRinged ? 2 : 1);
        context.DrawRectangle(ground, line, box.Deflate(_isRinged ? 1 : 0.5), 8, 8);
        if (Look == TileLook.Row)
        {
            RenderRow(context, box);
            return;
        }
        if (Look == TileLook.Sample)
        {
            RenderSample(context, box);
            return;
        }
        var room = box.Deflate(Look switch { TileLook.Icon => box.Width * 0.2, TileLook.Paper => box.Width * 0.08, _ => 8 });
        if (_item.Picture is { } name) _pictures.Draw(context, name, room, Colour("Mat.Text"), grows: true);
        var under = box.Bottom + 2;
        if (Look == TileLook.Template)
        {
            Write(context, _item.Label, Number("Mat.FontSizeSm", 13), "Mat.Text", new Rect(0, under, Bounds.Width, 18), isStrong: true);
            Write(context, _item.Detail, Number("Mat.FontSizeXs", 12), "Mat.TextMuted", new Rect(0, under + 18, Bounds.Width, 16));
        }
        else if (Look != TileLook.Combo) Write(context, _item.Label, Number("Mat.FontSizeXs", 12), "Mat.TextMuted", new Rect(0, under, Bounds.Width, 16), isCentred: true);
        if (Look == TileLook.Media) RenderSource(context, new Rect(0, under + (string.IsNullOrEmpty(_item.Label) ? 0 : 18), Bounds.Width, 14));
        if (_item.Chosen && !_isRinged) context.DrawRectangle(null, new Pen(Colour("Mat.Accent"), 2), box.Deflate(1), 8, 8);
        if (_item.Busy) RenderBusy(context, box);
        RenderDots(context);
    }

    /// <summary>Who made it and under which licence; some want both as links.</summary>
    private void RenderSource(DrawingContext context, Rect room)
    {
        _links.Clear();
        var size = Number("Mat.FontSizeXs", 12) - 1;
        if (_item.Links is not { Count: > 0 } links)
        {
            Write(context, _item.Detail, size, "Mat.TextMuted", room, isCentred: true);
            return;
        }
        var words = links.OfType<EditorTileLink>().Select(link => (link.Key, Text: Letters(link.Text ?? "", size, link.Key == _overLink ? "Mat.AccentText" : "Mat.TextMuted", room.Width))).ToList();
        const double gap = 9;
        // The last one, where it is from, is short and stays whole; the name before it gives way.
        for (var at = 0; at < words.Count - 1; at++) words[at].Text.MaxTextWidth = Math.Max(20, room.Width - words.Skip(at + 1).Sum(word => word.Text.Width + gap));
        var x = room.X + Math.Max(0, (room.Width - words.Sum(word => word.Text.Width) - gap * (words.Count - 1)) / 2);
        foreach (var (key, text) in words)
        {
            if (_links.Count > 0) context.DrawText(Letters("/", size, "Mat.TextFaint", gap), new Point(x - gap / 2 - 2, room.Y));
            context.DrawText(text, new Point(x, room.Y));
            var at = new Rect(x, room.Y, text.Width, room.Height);
            context.DrawLine(new Pen(Colour(key == _overLink ? "Mat.AccentText" : "Mat.BorderStrong"), 1), at.BottomLeft, at.BottomRight);
            _links.Add((at.Inflate(new Thickness(2, 1, 2, 4)), key));
            x += text.Width + gap;
        }
    }

    /// <summary>The page is getting it.</summary>
    private void RenderBusy(DrawingContext context, Rect box)
    {
        var plate = new Rect(box.Center.X - 18, box.Center.Y - 18, 36, 36);
        context.DrawRectangle(Colour("Mat.Surface"), new Pen(Colour("Mat.Border"), 1), plate, 18, 18);
        for (var dot = -1; dot <= 1; dot++) context.DrawEllipse(Colour("Mat.Accent"), null, plate.Center + new Vector(dot * 8, 0), 2.5, 2.5);
    }

    private string? LinkAt(Point at) => _links.FirstOrDefault(link => link.At.Contains(at)).Key;

    /// <summary>A line in its own letters, or an icon with words; at the right which font it is.</summary>
    private void RenderRow(DrawingContext context, Rect box)
    {
        var room = new Rect(16, 0, Math.Max(0, box.Width - 32), box.Height);
        if (_item.Detail is { Length: > 0 } detail)
        {
            var words = Letters(detail, Number("Mat.FontSizeXs", 12), "Mat.TextMuted", room.Width / 2);
            context.DrawText(words, new Point(room.Right - words.Width, (box.Height - words.Height) / 2));
            room = room.WithWidth(Math.Max(0, room.Width - words.Width - 12));
        }
        if (_item.Icon is { } icon && MatIcon.Find(icon) is { } outline)
        {
            using (context.PushTransform(Matrix.CreateScale(20.0 / 24, 20.0 / 24) * Matrix.CreateTranslation(room.X, (box.Height - 20) / 2)))
                context.DrawGeometry(null, new Pen(Colour("Mat.TextMuted"), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), outline);
            room = new Rect(room.X + 32, room.Y, Math.Max(0, room.Width - 32), room.Height);
        }
        using var clip = context.PushClip(room);
        if (_item.Picture is { } name && _pictures.Draw(context, name, room, Colour("Mat.Text"), isAtLeft: true)) return;
        var label = Letters(_item.Label ?? "", Number("Mat.FontSizeSm", 13), "Mat.Text", room.Width);
        context.DrawText(label, new Point(room.X, (box.Height - label.Height) / 2));
    }

    /// <summary>A name, a line in its own letters below it, and what a press does.</summary>
    private void RenderSample(DrawingContext context, Rect box)
    {
        var size = Number("Mat.FontSizeSm", 13);
        var colour = _item.Off ? "Mat.TextMuted" : "Mat.AccentText";
        var does = Letters(_item.Detail ?? "", size, colour, 200);
        var x = box.Right - 16 - does.Width;
        context.DrawText(does, new Point(x, (box.Height - does.Height) / 2));
        if (_item.Icon is { } icon && MatIcon.Find(icon) is { } outline)
        {
            x -= 24;
            using (context.PushTransform(Matrix.CreateScale(16.0 / 24, 16.0 / 24) * Matrix.CreateTranslation(x, (box.Height - 16) / 2)))
                context.DrawGeometry(null, new Pen(Colour(colour), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), outline);
        }
        var room = new Rect(16, 0, Math.Max(0, x - 32), box.Height);
        Write(context, _item.Label, Number("Mat.FontSizeXs", 12), "Mat.TextMuted", new Rect(room.X, 9, room.Width, 16));
        using (context.PushClip(room))
            if (_item.Picture is not { } name || !_pictures.Draw(context, name, new Rect(room.X, 28, room.Width, 36), Colour("Mat.Text"), isAtLeft: true)) Write(context, _item.Label, 18, "Mat.TextFaint", new Rect(room.X, 28, room.Width, 36));
        if (_item.Busy) RenderBusy(context, box);
    }

    private FormattedText Letters(string text, double size, string colour, double width, bool isStrong = false) =>
        new(text, MatLanguage.Culture, FlowDirection.LeftToRight, new Typeface(Avalonia.Controls.Documents.TextElement.GetFontFamily(this), weight: isStrong ? FontWeight.SemiBold : FontWeight.Normal), size, Colour(colour)) { MaxTextWidth = Math.Max(1, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    private void Write(DrawingContext context, string? text, double size, string colour, Rect room, bool isStrong = false, bool isCentred = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        var words = Letters(text, size, colour, room.Width, isStrong);
        if (isCentred) words.TextAlignment = TextAlignment.Center;
        context.DrawText(words, new Point(room.X, room.Y + (room.Height - words.Height) / 2));
    }

    /// <summary>The colours of a motif, or which of the variants of a template it is.</summary>
    private void RenderDots(DrawingContext context)
    {
        if (DotsAt is not { } top || _item.Variants is not { } all) return;
        var edge = new Pen(new SolidColorBrush(((ISolidColorBrush)Colour("Mat.Text")).Color, 0.24), 1);
        for (var at = 0; at < all.Count && at < ShownDots; at++)
        {
            var middle = DotOf(at, top);
            if (Look == TileLook.Template)
            {
                context.DrawEllipse(Colour(at == _item.Current ? "Mat.Accent" : "Mat.BorderStrong"), null, middle, 4, 4);
                continue;
            }
            if (at == _item.Current) context.DrawEllipse(null, new Pen(Colour("Mat.TextMuted"), 1), middle, 7, 7);
            RenderColours(context, all[at]?.Colours ?? [], middle, 5);
            context.DrawEllipse(null, edge, middle, 4.5, 4.5);
        }
        if (all.Count > ShownDots) Write(context, "+" + (all.Count - ShownDots), 10, "Mat.TextMuted", new Rect(DotOf(ShownDots, top).X - 5, top, 20, Look == TileLook.Template ? 20 : Dots));
    }

    private static void RenderColours(DrawingContext context, IReadOnlyList<string> colours, Point middle, double radius)
    {
        for (var at = 0; at < colours.Count; at++)
        {
            if (!Color.TryParse(colours[at], out var colour)) continue;
            var brush = new SolidColorBrush(colour);
            if (colours.Count == 1)
            {
                context.DrawEllipse(brush, null, middle, radius, radius);
                return;
            }
            Point On(double turn) => middle + new Vector(Math.Sin(turn * 2 * Math.PI), -Math.Cos(turn * 2 * Math.PI)) * radius;
            var piece = new StreamGeometry();
            using (var path = piece.Open())
            {
                path.BeginFigure(middle, isFilled: true);
                path.LineTo(On((double)at / colours.Count));
                path.ArcTo(On((double)(at + 1) / colours.Count), new Size(radius, radius), 0, isLargeArc: false, SweepDirection.Clockwise);
                path.EndFigure(isClosed: true);
            }
            context.DrawGeometry(brush, null, piece);
        }
    }

    private int ShownDots => Look == TileLook.Template ? Math.Min(_item.Variants!.Count, Math.Max(1, (int)(Bounds.Width / 20) - 1)) : (int)Math.Min(_item.Variants!.Count, Bounds.Width < 64 ? 3 : MostDots);

    private Point DotOf(int at, double top)
    {
        if (Look == TileLook.Template) return new Point(at * 20 + 6, top + 10);
        var count = ShownDots;
        var width = count * 13 - 3 + (_item.Variants!.Count > count ? 16 : 0);
        return new Point((Bounds.Width - width) / 2 + at * 13 + 5, top + Dots / 2);
    }

    // ---------------------------------------------------------------------------------------- hand and keys

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _overLink = null;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var how = e.GetCurrentPoint(this).Properties;
        if (how.IsRightButtonPressed && _item.Variants is { Count: > 1 } && Look != TileLook.Template) Opening?.Invoke(this);
        if (!how.IsLeftButtonPressed) return;
        _pressed = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pressed is null && LinkAt(e.GetPosition(this)) is var over && over != _overLink)
        {
            _overLink = over;
            InvalidateVisual();
        }
        if (_pressed is not { } from) return;
        var at = e.GetPosition(this);
        if (!_isDragging)
        {
            var way = at - from;
            if (Math.Sqrt(way.X * way.X + way.Y * way.Y) < (e.Pointer.Type == PointerType.Touch ? TouchSlack : MouseSlack) || DotsAt is { } dots && from.Y >= dots) return;
            // Now it is no scrolling any more.
            e.PreventGestureRecognition();
            _isDragging = true;
            Dragged?.Invoke(this, DragPhase.Start, this.PointToScreen(from));
        }
        Dragged?.Invoke(this, DragPhase.Move, this.PointToScreen(at));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressed is not { } from || e.InitialPressMouseButton != MouseButton.Left) return;
        var at = e.GetPosition(this);
        var wasDragging = _isDragging;
        (_pressed, _isDragging) = (null, false);
        e.Pointer.Capture(null);
        e.Handled = true;
        if (wasDragging) Dragged?.Invoke(this, DragPhase.End, this.PointToScreen(at));
        else if (new Rect(Bounds.Size).Contains(at)) Press(from);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        LetGo();
    }

    /// <summary>It does not go where it was dragged to.</summary>
    public void LetGo()
    {
        var wasDragging = _isDragging;
        (_pressed, _isDragging) = (null, false);
        if (wasDragging) Dragged?.Invoke(this, DragPhase.Cancel, default);
    }

    private void Press(Point at)
    {
        if (LinkAt(at) is { } link)
        {
            Linked?.Invoke(this, link);
            return;
        }
        if (DotsAt is { } dots && at.Y >= dots)
        {
            if (Look != TileLook.Template) Opening?.Invoke(this);
            else if ((int)((at.X + 4) / 20) is var dot && dot < ShownDots) Turned?.Invoke(this, dot);
            else if (_item.Variants!.Count > ShownDots) Turned?.Invoke(this, (_item.Current + 1) % _item.Variants.Count);
            return;
        }
        Pressed?.Invoke(this, false);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var hasMore = _item.Variants is { Count: > 1 };
        if (e.Key is Key.Enter or Key.Space && e.KeyModifiers == KeyModifiers.None) Pressed?.Invoke(this, true);
        else if (hasMore && (e.Key is Key.Apps || e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Shift))
        {
            if (Look == TileLook.Template) Turned?.Invoke(this, (_item.Current + 1) % _item.Variants!.Count);
            else Opening?.Invoke(this);
        }
        else return;
        e.Handled = true;
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        _isRinged = e.NavigationMethod != NavigationMethod.Pointer;
        InvalidateVisual();
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        _isRinged = false;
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
        LetGo();
    }

    private void OnCame(string name)
    {
        if (name == _item.Picture) InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SideTile tile) : ControlAutomationPeer(tile), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;
        public void Invoke()
        {
            if (tile.IsEffectivelyEnabled) tile.Pressed?.Invoke(tile, true);
        }
    }
}
