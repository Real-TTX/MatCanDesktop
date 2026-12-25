using Avalonia.Controls;
using Avalonia.Layout;
using MatCanDesktop.Core.Models;
using MatCanDesktop.Core.Server;

namespace MatCanDesktop.Controls;

/// <summary>Where a new design begins: on this computer, or in an area (and a folder) of the server.</summary>
internal sealed record Target(long? Space, long? Folder, string Name)
{
    public static Target Here => new(null, null, T("Dieser Computer", "This computer"));
    public bool IsHere => Space is null;
}

/// <summary>"New designs in …": only there while this computer is connected to a server. What is chosen stays chosen.</summary>
internal sealed class TargetChooser : StackPanel
{
    private readonly MainWindow _window;
    private readonly Target? _folder;
    private readonly ComboBox _box = new ComboBox { MinWidth = 210 }.Named(T("Neue Designs in", "New designs in"));
    private List<Target> _targets = [];
    private bool _isFilling;

    /// <param name="folder">The folder somebody comes from: chosen this time, and not kept.</param>
    public TargetChooser(MainWindow window, Target? folder = null)
    {
        (_window, _folder) = (window, folder);
        (Orientation, Spacing, VerticalAlignment) = (Orientation.Horizontal, 8, VerticalAlignment.Center);
        var label = Ui.Text(T("Neue Designs in", "New designs in"), "MatText.Muted", wraps: false);
        label.VerticalAlignment = VerticalAlignment.Center;
        Children.AddRange([label, _box]);
        _box.SelectionChanged += (_, _) => { if (!_isFilling && Chosen != _folder) window.Core.Settings.Update(settings => settings with { NewIn = Chosen is { Space: { } space } target ? new PlaceChoice(space, target.Name) : null }); };
        AttachedToVisualTree += (_, _) => { window.PlacesChanged += Fill; Fill(); };
        DetachedFromVisualTree += (_, _) => window.PlacesChanged -= Fill;
        Fill();
    }

    public Target Chosen => _targets.ElementAtOrDefault(_box.SelectedIndex) ?? Target.Here;

    public static string NameOf(ServerPlace place) => place.IsPersonal ? T("Meine Designs", "My designs") : place.Name;

    public void Fill()
    {
        IsVisible = _window.Core.Server is not null;
        var places = _window.Core.Server?.Places ?? [];
        var kept = _window.Core.Server is null ? null : _window.Core.Settings.Read().NewIn;
        List<Target> targets = [Target.Here, .. places.Where(place => place.CanCreate).Select(place => new Target(place.Id, null, NameOf(place)))];
        // The server has not answered (yet): what was chosen stays.
        if (places.Count == 0 && kept is not null) targets.Add(new Target(kept.Id, null, kept.Name));
        var chosen = _folder is not null ? Chosen.IsHere && _targets.Count > 0 ? Target.Here : _folder : kept is null ? Target.Here : targets.Find(target => target.Space == kept.Id) ?? Target.Here;
        if (_folder is not null) targets.Add(_folder);
        _isFilling = true;
        _targets = targets;
        _box.ItemsSource = targets.Select(target => target.IsHere ? target.Name : F("Server: {0}", "Server: {0}", target.Name)).ToList();
        _box.SelectedIndex = Math.Max(0, targets.IndexOf(chosen));
        _isFilling = false;
    }
}
