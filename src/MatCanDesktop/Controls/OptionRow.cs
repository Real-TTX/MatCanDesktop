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
/// The row between the title bar and the open design: what can be done with what is chosen. The page describes it (<see cref="EditorOptions"/>, docs/HOST.md in MatCan), this draws it, with the flyouts and
/// the menus that open from it, and sends what somebody does as an order. It has no knowledge of designs. A page from before that contract keeps its own row, then this one stays away.
/// </summary>
internal sealed class OptionRow : Border
{
    public const double RowHeight = 48;
    private const double Gap = 4;

    /// <param name="Id">What the page calls it; null for "Mehr", which only the window has.</param>
    /// <param name="At">Where it hangs. A press there closes it.</param>
    private sealed record Shown(string? Id, Control At, PopupFlyoutBase Flyout, MatFormView? View = null)
    {
        /// <summary>The fields of the form as they were drawn.</summary>
        public string Mark { get; set; } = "";
        /// <summary>The page knows that it is gone, or need not.</summary>
        public bool IsSilent { get; set; }
    }

    private readonly Func<OptionOrder, bool> _tell;
    private readonly OptionParts _parts;
    private readonly MatOrders _orders;
    private readonly StackPanel _line = new() { Orientation = Orientation.Horizontal, Spacing = Gap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _more;
    private readonly List<OptionParts.Part> _row = [], _inMore = [];
    private readonly List<EditorControl> _away = [];
    private EditorOptions? _options;
    private Shown? _shown;
    /// <summary>The control that was pressed last, and the button of it.</summary>
    private (string Key, Control At)? _pressed;
    /// <summary>The page has not answered that press yet.</summary>
    private bool _isAsked;

    /// <param name="tell">Sends an order to the page; false when there is none.</param>
    public OptionRow(Func<OptionOrder, bool> tell)
    {
        _tell = tell;
        _orders = new MatOrders((_, order) => _tell((OptionOrder)order));
        _parts = new OptionParts(Pictures);
        _parts.Pressed += Press;
        _parts.Filled += (control, value, isMoving) => _orders.Send("fill", n => new OptionOrder(n, "fill", control.Key, Value: value, Moving: isMoving), isMoving);
        _parts.KeysChanged += () => Done?.Invoke();

        _more = MatOptions.IconButton("more-horizontal", T("Mehr", "More"));
        _more.Click += (_, _) => { if (_shown?.At == _more) Close(); else ShowMore(); };
        Grid.SetColumn(_more, 1);
        (Height, Padding, BorderThickness, ClipToBounds, IsVisible) = (RowHeight, new Thickness(12, 0), new Thickness(0, 0, 0, 1), true, false);
        this.Use(BackgroundProperty, "Mat.Surface").Use(BorderBrushProperty, "Mat.Border");
        AutomationProperties.SetName(this, T("Optionen", "Options"));
        Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), ColumnSpacing = Gap, Children = { _line, _more } };
        SizeChanged += (_, e) => { if (e.WidthChanged) Fit(); };
        // What is open does not cover the row: one press goes from one button to the next. A press beside the buttons only closes.
        AddHandler(PointerPressedEvent, (_, e) => { if (_shown is { } shown && !(e.Source is Visual at && shown.At.IsVisualAncestorOf(at) || e.Source == shown.At)) Close(); }, RoutingStrategies.Tunnel);
    }

    /// <summary>The letters of the fonts, the effects, the pictures of a strip: the page makes them.</summary>
    public MatPictures Pictures { get; } = new();

    /// <summary>Something was done here and nothing is open: the keys belong to the design again, unless <see cref="HasKeys"/>.</summary>
    public event Action? Done;
    /// <summary>A flyout or a menu has opened: it needs the keys, and a press in the page closes it.</summary>
    public event Action? Opened;
    /// <summary>An order the page only carries out as the press of a person: it wants a colour from the screen.</summary>
    public event Action<OptionOrder>? Taking;

    /// <summary>Somebody types here, or something is open.</summary>
    public bool HasKeys => _shown is not null || MatChoiceBox.IsListOpen || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox { } text && this.IsVisualAncestorOf(text);
    /// <summary>Somebody types here or in what is open.</summary>
    public bool IsTyping => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox text && this.IsVisualAncestorOf(text) || _shown?.View?.IsTyping == true;
    public bool IsOpen => _shown is not null;

    /// <summary>For tests: what the page said last.</summary>
    internal EditorOptions? Options => _options;
    /// <summary>For tests.</summary>
    internal MatFormView? Form => _shown?.View;
    /// <summary>For tests: what is drawn in what is open.</summary>
    internal Visual? OpenContent => _shown?.Flyout is Flyout { Content: Visual content } ? content : Entries.OfType<Visual>().FirstOrDefault();
    /// <summary>For tests: what the menu shows that is open.</summary>
    internal IReadOnlyList<Control> Entries => (_shown?.Flyout as MatFreshMenu)?.Entries ?? [];
    /// <summary>For tests: what stands in "Mehr" now.</summary>
    internal IReadOnlyList<string> Away => [.. _away.Concat(Rest).Select(control => control.Key)];

    /// <summary>Another page: nothing is known of it yet.</summary>
    public void Clear()
    {
        Hide();
        _orders.Forget();
        Pictures.Clear();
        (_options, _pressed, _isAsked, IsVisible) = (null, null, false, false);
        _row.Clear();
        _line.Children.Clear();
    }

    // ---------------------------------------------------------------------------------------- the row

    /// <summary>What the page says of its row.</summary>
    public void Show(EditorOptions options)
    {
        // Older than what somebody has done since; the answer to that is on its way.
        if (!_orders.Take(options.N)) return;
        _options = options;
        IsVisible = true;
        var isOther = Arrange(_row, options.Row ?? [], _line, isInMore: false);
        if (isOther) Fit();
        ShowOpen(options);
        if (_shown is { Id: null }) FillMore();
        if (_shown is null && _isAsked) Done?.Invoke();
        _isAsked = false;
    }

    /// <summary>Draws what is new and fills what is there. A control keeps its button as long as it is the same: a flyout hangs on it, or somebody types in it.</summary>
    /// <returns>True when it may have another width.</returns>
    private bool Arrange(List<OptionParts.Part> parts, IReadOnlyList<EditorControl?> wanted, Panel line, bool isInMore)
    {
        var old = parts.ToList();
        var isOther = false;
        parts.Clear();
        foreach (var control in wanted)
        {
            var mark = OptionParts.MarkOf(control, isInMore);
            var at = old.FindIndex(part => part.Mark == mark);
            var part = at >= 0 ? old[at] : _parts.Make(control, isInMore);
            if (at >= 0)
            {
                old.RemoveAt(at);
                isOther |= part.Control is { } before && control is not null && (before.Text != control.Text || before.Hidden != control.Hidden);
                if (control is not null) OptionParts.Fill(part, control);
            }
            parts.Add(part);
        }
        foreach (var part in old) line.Children.Remove(part.Node);
        for (var i = 0; i < parts.Count; i++)
        {
            var node = parts[i].Node;
            if (i < line.Children.Count && line.Children[i] == node) continue;
            isOther = true;
            line.Children.Remove(node);
            line.Children.Insert(i, node);
        }
        return isOther || old.Count > 0;
    }

    private IEnumerable<EditorControl> Rest => _options?.Rest?.OfType<EditorControl>().Where(control => !control.Hidden) ?? [];

    /// <summary>What has no room goes into "Mehr", in the order the page names. A line stands only between two groups that are both there.</summary>
    private void Fit()
    {
        if (_options is null || Bounds.Width <= 0) return;
        foreach (var part in _row)
        {
            part.Node.IsVisible = part.Control?.Hidden != true;
            // A control tells the one around it only when it is measured again.
            part.Node.InvalidateMeasure();
            part.Node.Measure(Size.Infinity);
        }
        var room = Bounds.Width - Padding.Left - Padding.Right;
        var all = _row.Where(part => part.Node.IsVisible).Sum(part => part.Node.DesiredSize.Width + Gap);
        var hasRest = Rest.Any();
        _away.Clear();
        foreach (var key in _options.Leave ?? [])
        {
            if (all + (hasRest || _away.Count > 0 ? _more.Width : -Gap) <= room) break;
            if (_row.Find(part => part.Control?.Key == key && part.Node.IsVisible) is not { } part) continue;
            all -= part.Node.DesiredSize.Width + Gap;
            part.Node.IsVisible = false;
            _away.Add(part.Control!);
        }
        OptionParts.Part? line = null;
        var hasBefore = false;
        foreach (var part in _row)
        {
            if (part.Control is null)
            {
                part.Node.IsVisible = false;
                if (hasBefore) line = part;
            }
            else if (part.Node.IsVisible)
            {
                if (line is not null) line.Node.IsVisible = true;
                (line, hasBefore) = (null, true);
            }
        }
        // In "Mehr" they stand as they did in the row.
        _away.Sort((a, b) => _row.FindIndex(part => part.Control == a).CompareTo(_row.FindIndex(part => part.Control == b)));
        _more.IsVisible = hasRest || _away.Count > 0;
    }

    // ---------------------------------------------------------------------------------------- what opens

    private void Press(EditorControl control, string? part, Control at)
    {
        if (_shown?.At == at)
        {
            // Its own button again. A button that stays pressed has turned already.
            Close();
            if (_options is { } options) Arrange(_row, options.Row ?? [], _line, isInMore: false);
            return;
        }
        // From "Mehr": what opens hangs on that. A switch leaves it open, often a second one follows.
        if (_shown is { Id: null } && _inMore.Any(entry => entry.Node == at))
        {
            at = _more;
            if (control.On is null) Close();
        }
        _pressed = (control.Key, at);
        var x = at.TranslatePoint(default, this)?.X ?? 0;
        _orders.Send("press", n => new OptionOrder(n, "press", control.Key, part, Math.Round(x), Math.Round(at.Bounds.Width)));
        // The keys go back when the page has answered: something may open, which needs them.
        _isAsked = true;
    }

    private void ShowMore()
    {
        Close();
        var panel = new StackPanel { MinWidth = 220 };
        _inMore.Clear();
        Open(new Shown(null, _more, new Flyout { Content = panel }));
        FillMore();
    }

    private void FillMore()
    {
        if (_shown is not { Id: null, Flyout: Flyout { Content: StackPanel panel } }) return;
        var rest = Rest.ToList();
        if (_away.Count + rest.Count == 0)
        {
            Close();
            return;
        }
        Arrange(_inMore, [.. _away.Select(control => _row.Find(part => part.Control?.Key == control.Key)?.Control ?? control), .. _away.Count > 0 && rest.Count > 0 ? new EditorControl?[] { null } : [], .. rest], panel, isInMore: true);
    }

    /// <summary>The flyout or the menu of the page is there, is another one, or has gone.</summary>
    private void ShowOpen(EditorOptions options)
    {
        if (options.Form is { Id.Length: > 0 } form) ShowForm(form);
        else if (options.Menu is { Id.Length: > 0, Items: not null } menu)
        {
            // A menu that is open stays as it was.
            if (_shown?.Id == menu.Id) return;
            Hide();
            var fresh = new MatFreshMenu(() => Items(menu, menu.Items, []));
            Open(new Shown(menu.Id, AnchorOf(menu.Key), fresh));
        }
        else if (_shown is { Id: not null }) Hide();
    }

    private void ShowForm(EditorForm form)
    {
        List<MatField> fields = [.. (form.Fields ?? []).OfType<MatField>()];
        var mark = JsonSerializer.Serialize(fields);
        var drawn = new MatForm(form.Id, "options", form.Title ?? "", "", false, fields, []);
        var state = new MatFormState(form.Id, form.Values ?? new Dictionary<string, JsonElement>(), form.Hidden ?? [], Off: form.Off);
        if (_shown is { View: { } view } && _shown.Id == form.Id)
        {
            if (_shown.Mark != mark)
            {
                view.Change(drawn);
                _shown.Mark = mark;
            }
            view.Show(state);
            return;
        }
        Hide();
        // The colours have a measure and an edge of their own; with it they stand below the title. All others are wide enough for four words side by side.
        view = fields is [{ Kind: "paint" }]
            ? new MatFormView(drawn, isInDialog: false, Pictures) { Width = 296, Margin = new Thickness(-14, 0) }
            : new MatFormView(drawn, isInDialog: false, Pictures) { Width = Math.Clamp(form.Width, 332, 420) };
        view.Show(state);
        view.Filled += (key, value, isMoving) => _orders.Send("fill", n => new OptionOrder(n, "fill", key, Form: form.Id, Value: value, Moving: isMoving), isMoving);
        view.Taking += key => _orders.Send("take", n =>
        {
            var order = new OptionOrder(n, "take", key, Form: form.Id);
            Dispatcher.UIThread.Post(() => Taking?.Invoke(order));
            return order;
        });
        var body = new StackPanel { Spacing = 12 };
        if (form.Title is { Length: > 0 } title) body.Children.Add(MatOptions.Words(title, isStrong: true));
        body.Children.Add(view);
        var most = Math.Max(240, (TopLevel.GetTopLevel(this)?.ClientSize.Height ?? 700) - 160);
        var scroll = new ScrollViewer { Content = body, MaxHeight = most, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Open(new Shown(form.Id, AnchorOf(form.Key), new Flyout { Content = scroll }, view) { Mark = mark });
    }

    /// <summary>The button that was pressed, else the control the page names, else "Mehr", where it stands then.</summary>
    private Control AnchorOf(string? key)
    {
        if (_pressed is { } pressed && pressed.Key == key && pressed.At.IsEffectivelyVisible) return pressed.At;
        if (_row.Find(part => part.Control?.Key == key && part.Node.IsVisible) is { } part) return part.Node;
        return _more.IsVisible ? _more : _line;
    }

    private void Open(Shown shown)
    {
        _shown = shown;
        (shown.Flyout.Placement, shown.Flyout.OverlayInputPassThroughElement) = (PlacementMode.BottomEdgeAlignedLeft, this);
        shown.Flyout.Closed += (_, _) => OnClosed(shown);
        Opened?.Invoke();
        shown.Flyout.ShowAt(shown.At);
        LeaveFields();
    }

    /// <summary>When something opens or closes the focus goes to the next best field, also to one of the row: then a letter that is meant for the design would be typed there. Only the search of a list takes the keys by itself.</summary>
    private void LeaveFields()
    {
        var focus = TopLevel.GetTopLevel(this)?.FocusManager;
        // Cleared in a flyout, the window goes back to the field it had before: so once more there.
        for (var round = 0; round < 3 && focus?.GetFocusedElement() is TextBox text && text.FindAncestorOfType<MatPickList>() is null; round++) focus.ClearFocus();
    }

    /// <summary>Closes what is open, as somebody does who presses beside it.</summary>
    public void Close() => _shown?.Flyout.Hide();

    /// <summary>The page has closed it.</summary>
    private void Hide()
    {
        if (_shown is not { } shown) return;
        shown.IsSilent = true;
        shown.Flyout.Hide();
    }

    private void OnClosed(Shown shown)
    {
        if (_shown == shown) _shown = null;
        _pressed = null;
        LeaveFields();
        if (shown is { Id: { } id, IsSilent: false }) _orders.Send("close", n => new OptionOrder(n, "close", Id: id));
        Done?.Invoke();
    }

    private IEnumerable<Control> Items(EditorMenu menu, IReadOnlyList<EditorEntry?> entries, int[] above)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i] is not { } entry)
            {
                yield return new Separator();
                continue;
            }
            int[] at = [.. above, i];
            if (entry.Header)
            {
                yield return new MenuItem { Header = MatOptions.Words(entry.Label ?? ""), IsHitTestVisible = false, Focusable = false };
                continue;
            }
            var item = new MenuItem { Header = entry.Label, IsEnabled = !entry.Disabled };
            var icon = entry.Checked ? "check" : entry.Icon;
            if (icon is not null && OptionParts.HasIcon(icon)) item.Icon = new MatIcon { Icon = icon, Size = 16 };
            if (entry.Danger) item.Use(TemplatedControl.ForegroundProperty, "Mat.Danger");
            if (entry.Reason is { Length: > 0 } reason)
            {
                ToolTip.SetTip(item, reason);
                ToolTip.SetShowOnDisabled(item, true);
            }
            if (entry.Items is { } below) item.ItemsSource = Items(menu, below, at).ToList();
            else item.Click += (_, _) =>
            {
                if (_shown?.Id == menu.Id) _shown.IsSilent = true;
                _orders.Send("choose", n => new OptionOrder(n, "choose", Id: menu.Id, At: at));
            };
            yield return item;
        }
    }
}
