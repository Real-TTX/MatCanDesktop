using Avalonia.Controls;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>The designs somebody has ticked, and at the foot of the page what can be done with all of them.</summary>
/// <param name="tiles">The tiles that are there right now.</param>
/// <param name="actions">The buttons; the last one is the one that deletes.</param>
internal sealed class Ticks(MatPage frame, Func<IEnumerable<Tile>> tiles, Func<IReadOnlyList<Button>> actions)
{
    private readonly HashSet<long> _ids = [];

    public bool Has(long id) => _ids.Contains(id);

    public void Set(long id, bool isTicked)
    {
        if (isTicked) _ids.Add(id); else _ids.Remove(id);
        Show();
    }

    /// <summary>What is gone cannot stay ticked.</summary>
    public void Keep(IEnumerable<long> there)
    {
        if (_ids.Count == 0) return;
        _ids.IntersectWith(there);
        Show();
    }

    public void Clear()
    {
        _ids.Clear();
        foreach (var tile in tiles()) tile.IsTicked = false;
        Show();
    }

    private void Show()
    {
        if (_ids.Count == 0)
        {
            frame.SetFooter(null);
            return;
        }
        var count = Ui.Text(F("{0} ausgewählt", "{0} selected", _ids.Count), wraps: false);
        count.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var buttons = actions();
        MatActionBar.SetSeparated(buttons[^1], true);
        var bar = new MatActionBar { Children = { count } };
        bar.Children.AddRange([.. buttons.SkipLast(1), Ui.Button("x", T("Auswahl aufheben", "Clear selection"), Clear), buttons[^1]]);
        frame.SetFooter(bar);
    }
}
