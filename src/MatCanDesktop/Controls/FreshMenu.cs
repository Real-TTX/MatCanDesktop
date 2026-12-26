using Avalonia.Controls;

namespace MatCanDesktop.Controls;

/// <summary>A menu whose entries are made each time it opens. (Entries put into the list of a <see cref="MenuFlyout"/> while it opens do not show.)</summary>
internal sealed class FreshMenu(Func<IEnumerable<Control>> make) : MenuFlyout
{
    private MenuFlyoutPresenter? _presenter;

    /// <summary>For tests: what it showed last.</summary>
    public IReadOnlyList<Control> Entries { get; private set; } = [];

    protected override Control CreatePresenter() => _presenter = new MenuFlyoutPresenter();

    protected override void OnOpening(System.ComponentModel.CancelEventArgs args)
    {
        Entries = [.. make()];
        _presenter!.ItemsSource = Entries;
        base.OnOpening(args);
    }
}
