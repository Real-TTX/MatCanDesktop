using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using MatCanDesktop.Core.Editor;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>
/// The tiles of a block of the column, in columns. There may be two thousand, so only those in view are there (<see cref="SideTile"/>), and who has the keys or is being dragged. One stop for the Tab key; the
/// arrows go from tile to tile.
/// </summary>
internal sealed class TileGrid : Panel
{
    /// <summary>So far beside the view the tiles are there already.</summary>
    private const double Ahead = 240;

    private readonly MatPictures _pictures;
    private readonly Dictionary<string, SideTile> _made = new(StringComparer.Ordinal);
    private readonly Stack<SideTile> _spare = new();
    private readonly List<double> _tops = [];
    private IReadOnlyList<EditorTile> _items = [];
    private TileLook _look;
    private int _columns = 1;
    private double _width, _tile;
    private Rect? _view;
    private string? _kept;
    private bool _hasMore, _hasAsked;

    public TileGrid(MatPictures pictures)
    {
        _pictures = pictures;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        EffectiveViewportChanged += (_, e) =>
        {
            _view = e.EffectiveViewport;
            if (_width > 0 && RowsIn(_view.Value) != _shown) InvalidateMeasure();
            AskForMore();
        };
    }

    /// <summary>For tests.</summary>
    public IReadOnlyList<EditorTile> Items => _items;
    /// <summary>For tests.</summary>
    public IEnumerable<SideTile> Made => _made.Values;

    public event Action<SideTile, bool>? Pressed;
    public event Action<SideTile, int>? Turned;
    public event Action<SideTile>? Opening;
    public event Action<SideTile, string>? Linked;
    public event Action<SideTile, DragPhase, PixelPoint>? Dragged;
    /// <summary>Its end is in view, and there are more.</summary>
    public event Action? NeedsMore;

    public void Show(IReadOnlyList<EditorTile> items, TileLook look, int columns, bool hasMore)
    {
        var isOther = !_items.SequenceEqual(items) || _look != look || _columns != columns;
        if (_items.Count != items.Count || hasMore != _hasMore) _hasAsked = false;
        (_items, _look, _columns, _hasMore) = (items, look, Math.Max(1, columns), hasMore);
        if (isOther)
        {
            _width = 0;
            InvalidateMeasure();
        }
        // The page is longer now: ask when that has its place.
        if (hasMore) Avalonia.Threading.Dispatcher.UIThread.Post(AskForMore, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void AskForMore()
    {
        if (!_hasMore || _hasAsked || _view is not { } view || view.Height <= 0 || view.Bottom + Ahead < Bounds.Height) return;
        _hasAsked = true;
        NeedsMore?.Invoke();
    }

    // ---------------------------------------------------------------------------------------- the tiles in view

    private (int First, int Last) _shown = (0, -1);

    private void Fit(double width)
    {
        if (width == _width) return;
        _width = width;
        var gap = SideTile.GapOf(_look);
        _tile = Math.Max(1, Math.Floor((width - gap * (_columns - 1)) / _columns));
        _tops.Clear();
        var top = 0.0;
        for (var at = 0; at < _items.Count; at += _columns)
        {
            _tops.Add(top);
            var height = 0.0;
            for (var i = at; i < Math.Min(at + _columns, _items.Count); i++) height = Math.Max(height, SideTile.HeightOf(_items[i], _look, _tile));
            top += height + gap;
        }
        _tops.Add(top);
    }

    private (int First, int Last) RowsIn(Rect view)
    {
        var rows = _tops.Count - 1;
        if (rows <= 0) return (0, -1);
        int RowAt(double y) => Math.Clamp(_tops.BinarySearch(y) is var at && at < 0 ? ~at - 1 : at, 0, rows - 1);
        return (RowAt(view.Top - Ahead), RowAt(view.Bottom + Ahead));
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 304 : available.Width;
        Fit(width);
        // Nobody has said yet what is in view: a screen of them.
        _shown = RowsIn(_view is { Height: > 0 } view ? view : new Rect(0, 0, width, 600));
        var wanted = new Dictionary<string, EditorTile>(StringComparer.Ordinal);
        for (var at = _shown.First * _columns; at < Math.Min((_shown.Last + 1) * _columns, _items.Count); at++) wanted[_items[at].Key] = _items[at];
        foreach (var item in _items) if (_made.TryGetValue(item.Key, out var held) && (held.IsDragging || held.IsFocused) || item.Key == _kept) wanted[item.Key] = item;
        foreach (var (key, tile) in _made.ToList())
        {
            if (wanted.ContainsKey(key)) continue;
            _made.Remove(key);
            tile.LetGo();
            tile.IsVisible = false;
            _spare.Push(tile);
        }
        foreach (var (key, item) in wanted)
        {
            if (!_made.TryGetValue(key, out var tile))
            {
                if (!_spare.TryPop(out tile)) Children.Add(tile = Make());
                _made[key] = tile;
                tile.IsVisible = true;
            }
            tile.Show(item, _look);
            tile.Measure(new Size(_tile, SideTile.HeightOf(item, _look, _tile)));
        }
        return new Size(width, _items.Count == 0 ? 0 : Math.Max(0, _tops[^1] - SideTile.GapOf(_look)));
    }

    private SideTile Make()
    {
        var tile = new SideTile(_pictures);
        tile.Pressed += (at, isByKeys) => Pressed?.Invoke(at, isByKeys);
        tile.Turned += (at, variant) => Turned?.Invoke(at, variant);
        tile.Opening += at => Opening?.Invoke(at);
        tile.Linked += (at, link) => Linked?.Invoke(at, link);
        tile.Dragged += (at, phase, where) => Dragged?.Invoke(at, phase, where);
        return tile;
    }

    protected override Size ArrangeOverride(Size final)
    {
        var gap = SideTile.GapOf(_look);
        for (var at = 0; at < _items.Count; at++)
            if (_made.TryGetValue(_items[at].Key, out var tile) && tile.Item.Key == _items[at].Key)
                tile.Arrange(new Rect(at % _columns * (_tile + gap), _tops[at / _columns], _tile, SideTile.HeightOf(_items[at], _look, _tile)));
        return final;
    }

    // ---------------------------------------------------------------------------------------- the keys

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || _made.Values.FirstOrDefault(tile => tile.IsFocused) is not { } from) return;
        var at = IndexOf(from.Item.Key);
        int? to = e.Key switch
        {
            Key.Left => at - 1, Key.Right => at + 1, Key.Up => at - _columns, Key.Down => at + _columns, Key.Home => 0, Key.End => _items.Count - 1,
            _ => null
        };
        if (to is not { } next) return;
        e.Handled = true;
        if (next >= 0 && next < _items.Count) FocusOn(next);
    }

    private int IndexOf(string key)
    {
        for (var at = 0; at < _items.Count; at++) if (_items[at].Key == key) return at;
        return -1;
    }

    private void FocusOn(int at)
    {
        _kept = _items[at].Key;
        InvalidateMeasure();
        UpdateLayout();
        if (_made.TryGetValue(_kept, out var tile))
        {
            tile.Focus(NavigationMethod.Directional);
            tile.BringIntoView();
        }
        _kept = null;
    }
}
