using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace MatCanDesktop.Controls;

/// <summary>Tiles that scroll. Only as many are made as somebody has scrolled to.</summary>
internal sealed class TileList : ScrollViewer
{
    /// <summary>For the ring around the tile that has the focus, and for the scroll bar.</summary>
    public static readonly Thickness Room = new(3, 3, 16, 12);
    private const int Step = 36;
    private readonly TilePanel _panel = new();
    private IReadOnlyList<Func<Control>> _tiles = [];

    /// <summary>Somebody has come near the end of everything there is so far.</summary>
    public event Action? EndReached;

    public TileList()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Padding = Room;
        Content = _panel;
        ScrollChanged += (_, _) => AddMore();
        SizeChanged += (_, _) => AddMore();
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public IReadOnlyList<Control> Tiles => _panel.Children;

    /// <param name="isFresh">Other tiles than before (another search): it starts at the top.</param>
    public void Show<T>(IReadOnlyList<T> items, Func<T, Control> make, bool isFresh)
    {
        var count = isFresh ? Step : Math.Max(Step, _panel.Children.Count);
        var offset = isFresh ? default : Offset;
        _tiles = [.. items.Select(item => (Func<Control>)(() => make(item)))];
        _panel.Children.Clear();
        Add(count);
        Offset = offset;
    }

    /// <summary>More of the same, after what is there.</summary>
    public void Append<T>(IEnumerable<T> items, Func<T, Control> make)
    {
        _tiles = [.. _tiles, .. items.Select(item => (Func<Control>)(() => make(item)))];
        AddMore();
    }

    private void AddMore()
    {
        if (Offset.Y + Viewport.Height <= Extent.Height - 700) return;
        if (_panel.Children.Count < _tiles.Count) Add(Step);
        else if (_tiles.Count > 0) EndReached?.Invoke();
    }

    private void Add(int count) => _panel.Children.AddRange(_tiles.Skip(_panel.Children.Count).Take(count).Select(make => make()).ToList());
}
