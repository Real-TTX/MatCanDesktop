using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Editor;
using MatDesktop;
using System.Text.Json;

namespace MatCanDesktop.Dialogs;

/// <summary>
/// What the editor asks (docs/HOST.md in MatCan, "Dialogs, questions and menus"), as a window: a form, or blocks as in the column (the browser of the pictures, sharing). It stays until the editor has taken the answer or says that there is
/// nothing to answer any more.
/// </summary>
internal sealed class PageDialog : MatWindow
{
    private const double Edge = 24;

    private readonly MatOrders _orders;
    private readonly MatPictures _pictures;
    private readonly MatInfoBar _problem = new() { Margin = new Thickness(Edge, 0, Edge, 14) };
    private readonly TextBlock _status = Ui.Text("", "MatText.Muted");
    /// <summary>The same words where the pictures would be, when there are none.</summary>
    private readonly TextBlock _nothing = Ui.Text("", "MatText.Muted");
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right }, _left = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _copies = new(StringComparer.Ordinal);
    private readonly Border _over = new() { IsVisible = false, IsHitTestVisible = false, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), Margin = new Thickness(12) };

    // The browser of the pictures.
    private readonly SideParts? _parts;
    private readonly HeadPanel _headPanel = new();
    private readonly StackPanel _blockPanel = new();
    private readonly List<SideParts.Part> _headParts = [], _blockParts = [];
    private readonly ScrollViewer _scroll;
    private string _place = "";
    private bool _isAnswered;

    /// <param name="most">So high its fields may get before they scroll.</param>
    public PageDialog(EditorDialog dialog, MatOrders orders, MatPictures pictures, double most = 560)
    {
        (Id, _orders, _pictures) = (dialog.Id, orders, pictures);
        var isWide = dialog.Form is null;
        (Title, Width, CanResize, ShowInTaskbar, WindowStartupLocation) = (dialog.Title, WidthOf(dialog), isWide, false, WindowStartupLocation.CenterOwner);
        if (isWide) (Height, MinWidth, MinHeight) = (dialog.Narrow ? Math.Clamp(most + 90, 560, 720) : 680, dialog.Narrow ? 480 : 560, 420);
        // What only has something to read is no higher than that, and can be made larger.
        if (!isWide || IsForReading(dialog)) SizeToContent = SizeToContent.Height;
        if (isWide && IsForReading(dialog)) (Height, MinHeight, MaxHeight) = (double.NaN, 260, Math.Clamp(most + 90, 560, 720));
        _problem.Hide();
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _status.VerticalAlignment = VerticalAlignment.Center;
        (_nothing.HorizontalAlignment, _nothing.VerticalAlignment, _nothing.TextAlignment, _nothing.IsVisible) = (HorizontalAlignment.Center, VerticalAlignment.Center, TextAlignment.Center, false);
        _nothing.Margin = new Thickness(Edge);
        _status.MaxLines = 2;
        _status.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        Control body;
        if (isWide)
        {
            _parts = new SideParts(pictures, isInDialog: true);
            _parts.Pressed += (block, part) => Ask("press", block.Key, part: part);
            _parts.Filled += (block, value, isMoving) => _orders.Send("fill", n => new DialogOrder(n, "fill", Id, block.Key, Value: value), isMoving);
            _parts.FieldFilled += (block, field, value, isMoving) => _orders.Send("fill", n => new DialogOrder(n, "fill", Id, block.Key, field, Value: value, Moving: isMoving), isMoving);
            _parts.PersonPressed += (block, key, part) => Ask("press", block.Key, key, part);
            _parts.PersonFilled += (block, key, value) => _orders.Send("fill", n => new DialogOrder(n, "fill", Id, block.Key, key, Value: value));
            _parts.More += block => Ask("more", block.Key);
            _parts.TilePressed += (block, tile, _) => Ask("press", block.Key, tile.Item.Key);
            _parts.TileLinked += (block, tile, link) => Ask("press", block.Key, tile.Item.Key, link);
            body = _blockPanel;
            _blockPanel.Margin = new Thickness(Edge, 2, Edge, 12);
            _headPanel.Margin = new Thickness(Edge, 0, Edge, 12);
        }
        else
        {
            View = new MatFormView(FormOf(dialog), isInDialog: true, pictures, new MatFormKinds().Add("picture", Picture)) { Margin = new Thickness(Edge, 0) };
            View.Filled += (key, value, isMoving) => _orders.Send("fill", n => new DialogOrder(n, "fill", Id, key, Value: value, Moving: isMoving), isMoving);
            body = View;
        }
        _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = isWide ? double.PositiveInfinity : most, Content = body };
        var heading = Ui.Text(dialog.Title ?? "", "MatText.SectionTitle");
        heading.Margin = new Thickness(Edge, 22, Edge, 14);
        Grid.SetColumn(_status, 1);
        Grid.SetColumn(_right, 2);
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14, Margin = new Thickness(Edge, isWide ? 12 : 20, Edge, isWide ? 14 : 22), Children = { _left, _status, _right } };
        Control below = isWide ? new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = foot }.Use(Border.BorderBrushProperty, "Mat.Border") : foot;
        var grid = new Grid { RowDefinitions = new RowDefinitions(isWide ? "Auto,Auto,Auto,*,Auto" : "Auto,Auto,Auto,Auto,Auto") };
        Control[] rows = [heading, _headPanel, _problem, new Panel { Children = { _scroll, _nothing } }, below];
        for (var i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            grid.Children.Add(rows[i]);
        }
        Content = new Panel { Children = { grid, _over.Use(Border.BorderBrushProperty, "Mat.Accent") } };
        Show(dialog);
        Opened += (_, _) =>
        {
            if (isWide && SizeToContent != SizeToContent.Manual) (SizeToContent, MaxHeight) = (SizeToContent.Manual, double.PositiveInfinity);
            if (View?.First is { } first) first.Focus(NavigationMethod.Tab);
            else SearchField?.Focus();
        };
        Closing += (_, e) =>
        {
            // With its cross or Escape. The end of the program asks nobody.
            if (_isAnswered || e.CloseReason != WindowCloseReason.WindowClosing) return;
            _isAnswered = true;
            Ask("close");
        };
        DragDrop.SetAllowDrop(this, dialog.Drops);
        if (!dialog.Drops) return;
        AddHandler(DragDrop.DragEnterEvent, OnFilesOver);
        AddHandler(DragDrop.DragOverEvent, OnFilesOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => _over.IsVisible = false);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            _over.IsVisible = false;
            Send(e.DataTransfer.TryGetFiles());
        });
        AddHandler(KeyDownEvent, OnPasteKey, RoutingStrategies.Tunnel);
    }

    private static bool IsForReading(EditorDialog dialog) => dialog is { Narrow: true, Form: null, Blocks.Count: > 0 } && !(dialog.Head ?? []).Concat(dialog.Blocks).Any(block => block?.Kind == "search");

    private TextBox? SearchField => _headParts.Concat(_blockParts).Select(part => part.Node).OfType<TextBox>().FirstOrDefault();

    public string Id { get; }
    /// <summary>The form; null in the browser of the pictures.</summary>
    public MatFormView? View { get; }
    /// <summary>For tests: what stands in the browser of the pictures.</summary>
    internal IReadOnlyList<SideParts.Part> Parts => [.. _headParts, .. _blockParts];
    /// <summary>For tests.</summary>
    internal IReadOnlyDictionary<string, Button> Buttons => _buttons;
    internal IReadOnlyCollection<Button> Aside => [.. _left.Children.OfType<Button>()];
    internal string? Problem => _problem.Text;
    internal string? Status => _status.Text;

    /// <summary>Somebody has closed it: until the editor has heard of that it does not come back.</summary>
    public bool IsAnswered => _isAnswered;

    /// <summary>Files were dropped on it or pasted.</summary>
    public event Action<IReadOnlyList<PickedFile>>? Dropped;

    // ---------------------------------------------------------------------------------------- what stands in it

    public void Show(EditorDialog dialog)
    {
        if (View is { } view)
        {
            var form = FormOf(dialog);
            if (JsonSerializer.Serialize(form.Fields) != JsonSerializer.Serialize(view.Form.Fields)) view.Change(form);
            view.Show(new MatFormState(Id, dialog.Form?.Values ?? new Dictionary<string, JsonElement>(), dialog.Form?.Hidden ?? [], Off: dialog.Form?.Off));
        }
        if (_parts is { } parts)
        {
            parts.Arrange(_headPanel, _headParts, dialog.Head ?? []);
            parts.Arrange(_blockPanel, _blockParts, dialog.Blocks ?? []);
            // What had the keys has gone: somebody was found and taken.
            if (IsVisible && FocusManager?.GetFocusedElement() is null) SearchField?.Focus();
            // Something else is shown: begin at the top.
            var place = string.Join('|', (dialog.Head ?? []).Concat(dialog.Blocks ?? []).OfType<EditorBlock>().Where(block => block.Kind is "chips" or "search" || block.Kind == "list" && !dialog.Narrow).Select(block => MatFormView.TextOf(block.Value)));
            if (place != _place) _scroll.Offset = default;
            _place = place;
        }
        var isEmpty = _parts is not null && _blockParts.TrueForAll(part => !dialog.Narrow && part.Block.Kind != "tiles");
        _status.Text = _nothing.Text = dialog.Status;
        _nothing.IsVisible = isEmpty && !string.IsNullOrEmpty(dialog.Status);
        // Read aloud it stays, seen it stands once.
        _status.Opacity = isEmpty ? 0 : 1;
        if (dialog.Problem is { Length: > 0 } problem) _problem.Show(problem, MatInfoSeverity.Error);
        else _problem.Hide();
        ShowButtons([.. dialog.Buttons?.OfType<EditorDialogButton>() ?? []]);
    }

    private void ShowButtons(List<EditorDialogButton> wanted)
    {
        if (!wanted.Select(button => button.Key).SequenceEqual(_buttons.Keys))
        {
            _buttons.Clear();
            _left.Children.Clear();
            _right.Children.Clear();
            var isDanger = wanted.Exists(button => button.Look == "danger");
            foreach (var item in wanted)
            {
                var isNo = item.Key == "cancel";
                // Enter and Escape both leave everything as it is when the question is about losing something.
                var button = new Button { IsCancel = isNo, IsDefault = isDanger ? isNo : item.Look == "main" };
                if (item.Look is "main" or "danger") button.Theme = Ui.Theme(item.Look == "main" ? "MatButton.Primary" : "MatButton.Danger");
                if (item.Copy is null) button.Click += (_, _) => Press(item.Key);
                else SideParts.ToCopy(button, () => (_copies.GetValueOrDefault(item.Key) ?? "", item.Done));
                _buttons[item.Key] = button;
                // Of the buttons at the right the one that does it is the last.
                if (item.Aside) _left.Children.Add(button);
                else _right.Children.Insert(0, button);
            }
        }
        foreach (var item in wanted)
        {
            var button = _buttons[item.Key];
            if (item.Copy is not null) _copies[item.Key] = item.Copy;
            button.Content = item.Text;
            button.Named(item.Text ?? "");
            button.IsEnabled = !item.Off;
        }
    }

    private static MatForm FormOf(EditorDialog dialog) => new(dialog.Id, "dialog", dialog.Title ?? "", "", false, [.. dialog.Form?.Fields?.OfType<MatField>() ?? []], []);

    /// <summary>A picture as large as there is room: the sheet of a template.</summary>
    private (Control, Action<JsonElement?>) Picture(MatField field, MatFormView view)
    {
        var picture = new MatPicture(_pictures, field.Max > 0 ? field.Max : 280) { HorizontalAlignment = HorizontalAlignment.Center };
        var frame = new Border { Padding = new Thickness(14), CornerRadius = new CornerRadius(10), Child = picture }.Use(Border.BackgroundProperty, "Mat.Surface2").Named(field.Title ?? "");
        return (frame, now => picture.Show(MatFormView.TextOf(now)));
    }

    /// <summary>A question needs less room than a form, the shortcuts stand in two columns, the pictures in five.</summary>
    private static double WidthOf(EditorDialog dialog) => OperatingSystem.IsLinux() ? Math.Round(WidthFor(dialog) * 1.12) : WidthFor(dialog); // its fonts are wider

    private static double WidthFor(EditorDialog dialog)
    {
        var fields = dialog.Form?.Fields?.OfType<MatField>().ToList();
        if (fields is null) return dialog.Narrow ? 640 : 900;
        if (fields.Exists(field => field is { Kind: "picture", Max: > 400 })) return 860;
        if (fields.Exists(field => field.Kind == "keys")) return 860;
        if (fields.TrueForAll(field => field.Kind is "hint" or "note")) return 460;
        return dialog.Buttons is { Count: > 2 } ? 620 : 560;
    }

    // ---------------------------------------------------------------------------------------- what somebody does

    /// <summary>The editor has its answer.</summary>
    public void End()
    {
        _isAnswered = true;
        Close();
    }

    private void Ask(string what, string? key = null, string? item = null, string? part = null) => _orders.Send(what, n => new DialogOrder(n, what, Id, key, item, part));

    private void Press(string key)
    {
        if (_isAnswered) return;
        if (key == "cancel")
        {
            Close();
            return;
        }
        View?.Flush();
        Ask("press", key);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void OnFilesOver(object? sender, DragEventArgs e)
    {
        var fits = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = fits ? DragDropEffects.Copy : DragDropEffects.None;
        _over.IsVisible = fits;
        e.Handled = true;
    }

    private void Send(IEnumerable<IStorageItem>? items)
    {
        List<IStorageFile> files = [.. (items ?? []).OfType<IStorageFile>()];
        if (files.Count > 0) _ = SendAsync(files);
    }

    private async Task SendAsync(List<IStorageFile> files)
    {
        var dropped = new List<PickedFile>();
        foreach (var file in files) dropped.Add(new PickedFile(file.Name, await file.ReadAsync()));
        Dropped?.Invoke(dropped);
    }

    /// <summary>A picture in the clipboard comes in; words go into the search as everywhere.</summary>
    private void OnPasteKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || e.KeyModifiers != (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)) return;
        _ = PasteAsync();
    }

    private async Task PasteAsync()
    {
        if (Clipboard is not { } clipboard || await clipboard.TryGetDataAsync() is not { } data) return;
        using (data)
        {
            if (await data.TryGetFilesAsync() is { Length: > 0 } files) Send(files);
            else if (await data.TryGetTextAsync() is null && await data.TryGetBitmapAsync() is { } picture)
            {
                using var content = new MemoryStream();
                picture.Save(content);
                Dropped?.Invoke([new PickedFile(T("Bild.png", "Picture.png"), content.ToArray())]);
            }
        }
    }
}

/// <summary>What stays above the pictures, one below the other; a button stands at the end of the search before it.</summary>
internal sealed class HeadPanel : Panel
{
    private IEnumerable<(Control Node, Control? End)> Rows()
    {
        for (var at = 0; at < Children.Count; at++)
        {
            var end = at + 1 < Children.Count && Children[at] is TextBox && Children[at + 1] is Button button ? button : null;
            yield return (Children[at], end);
            if (end is not null) at++;
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        var height = 0.0;
        foreach (var (node, end) in Rows())
        {
            end?.Measure(available);
            node.Measure(available.WithWidth(Math.Max(0, available.Width - (end?.DesiredSize.Width + 8 ?? 0))));
            height += Math.Max(node.DesiredSize.Height, end?.DesiredSize.Height ?? 0);
        }
        return new Size(double.IsInfinity(available.Width) ? 0 : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var top = 0.0;
        foreach (var (node, end) in Rows())
        {
            var (height, width) = (Math.Max(node.DesiredSize.Height, end?.DesiredSize.Height ?? 0), end?.DesiredSize.Width ?? 0);
            end?.Arrange(new Rect(final.Width - width, top, width, height));
            node.Arrange(new Rect(0, top, Math.Max(0, final.Width - (end is null ? 0 : width + 8)), height));
            top += height;
        }
        return final;
    }
}

/// <summary>The questions of the editor, each a window above the one before, and the menu that opens at a point of the page.</summary>
/// <param name="owner">The window that shows the editor.</param>
/// <param name="canShow">It shows the editor.</param>
internal sealed class PageDialogs
{
    private readonly Window _owner;
    private readonly MatOrders _orders;
    private readonly MatPictures _pictures;
    private readonly Func<bool> _canShow;
    private readonly List<PageDialog> _open = [];
    private IReadOnlyList<EditorDialog> _wanted = [];
    private EditorPointMenu? _wantedMenu;
    private (string Id, MatFreshMenu Menu)? _menu;
    private bool _isSilent;

    public PageDialogs(Window owner, Func<DialogOrder, bool> tell, MatPictures pictures, Func<bool> canShow)
    {
        (_owner, _pictures, _canShow) = (owner, pictures, canShow);
        _orders = new MatOrders((_, order) => tell((DialogOrder)order));
    }

    /// <summary>Where the design is: a menu opens at a point of it.</summary>
    public required Control Page { get; init; }

    /// <summary>The one on top.</summary>
    public PageDialog? Top => _open.LastOrDefault(dialog => dialog.IsVisible);

    /// <summary>The entries of the menu at the pointer.</summary>
    public IReadOnlyList<Control> Menu => _menu?.Menu.Entries ?? [];

    /// <summary>A dialog or a menu is open.</summary>
    public bool IsOpen => _menu is not null || Top is not null;

    /// <summary>The last of them has gone.</summary>
    public event Action? Done;
    /// <summary>A menu has opened: a press in the page closes it.</summary>
    public event Action? Opened;
    /// <summary>Files for the dialog on top.</summary>
    public event Action<IReadOnlyList<PickedFile>>? Dropped;

    public void Show(EditorDialogs dialogs)
    {
        if (!dialogs.Same) (_wanted, _wantedMenu) = ([.. dialogs.Dialogs?.OfType<EditorDialog>().Where(dialog => !string.IsNullOrEmpty(dialog.Id)) ?? []], dialogs.Menu);
        // What the page has said meanwhile is older than what somebody has done since.
        if (!_orders.Take(dialogs.N)) return;
        Settle();
    }

    private void Settle()
    {
        var hadOne = _open.Count > 0;
        EndOthers();
        foreach (var wanted in _wanted)
        {
            var dialog = _open.Find(dialog => dialog.Id == wanted.Id);
            if (dialog is null)
            {
                if (!_canShow()) return;
                HideMenu();
                dialog = new PageDialog(wanted, _orders, _pictures, Math.Clamp(_owner.ClientSize.Height - 170, 420, 720));
                dialog.Dropped += files => Dropped?.Invoke(files);
                Window below = (Window?)Top ?? _owner;
                _open.Add(dialog);
                _ = dialog.ShowDialog(below);
            }
            else if (!dialog.IsAnswered) dialog.Show(wanted);
        }
        ShowMenu(_wantedMenu);
        if (hadOne && _open.Count == 0) Done?.Invoke();
    }

    /// <summary>The page is gone, and its questions with it.</summary>
    public void Forget()
    {
        (_wanted, _wantedMenu) = ([], null);
        _orders.Forget();
        HideMenu();
        EndOthers();
    }

    private void EndOthers()
    {
        // From the top: a window closes with the one it belongs to.
        foreach (var dialog in Enumerable.Reverse(_open).Where(dialog => _wanted.All(wanted => wanted.Id != dialog.Id)).ToList())
        {
            _open.Remove(dialog);
            dialog.End();
        }
    }

    /// <summary>Waits until nothing is asked any more, but not for ever.</summary>
    public async Task WaitAsync(TimeSpan most)
    {
        var end = DateTime.UtcNow + most;
        while (Top is not null && DateTime.UtcNow < end) await Task.Delay(50);
    }

    // ---------------------------------------------------------------------------------------- the menu

    private void ShowMenu(EditorPointMenu? menu)
    {
        if (menu is not { Id.Length: > 0, Items: { } items })
        {
            HideMenu();
            return;
        }
        // A menu that is open stays as it was.
        if (_menu?.Id == menu.Id || !_canShow()) return;
        HideMenu();
        var fresh = new MatFreshMenu(() => OptionParts.Entries(items, at =>
        {
            _isSilent = true;
            _orders.Send("choose", n => new DialogOrder(n, "choose", menu.Id, At: at));
        }))
        {
            Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopLeft,
            PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomRight, HorizontalOffset = menu.X, VerticalOffset = menu.Y
        };
        _isSilent = false;
        _menu = (menu.Id, fresh);
        fresh.Closed += (_, _) =>
        {
            if (_menu?.Menu != fresh) return;
            _menu = null;
            _wantedMenu = null;
            if (!_isSilent) _orders.Send("close", n => new DialogOrder(n, "close", menu.Id));
            Done?.Invoke();
        };
        Opened?.Invoke();
        fresh.ShowAt(Page);
    }

    /// <summary>Closes the menu, as somebody does who presses beside it.</summary>
    public void CloseMenu() => _menu?.Menu.Hide();

    /// <summary>The page has closed it.</summary>
    private void HideMenu()
    {
        if (_menu is not { } open) return;
        _isSilent = true;
        open.Menu.Hide();
    }
}
