using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>A place of designs and how it is: this computer or the server.</summary>
/// <param name="Words">What a line about it says: "24 Designs", "matcan.example.com".</param>
/// <param name="Colour">Of its dot; null for a place that is not there yet.</param>
/// <param name="Detail">More about it, for the tooltip.</param>
internal sealed record PlaceState(string Icon, string Words, string? Colour, string Detail);

/// <summary>In the middle of the title bar: the place whose designs the window shows, and the way to the other ones.</summary>
internal sealed class PlaceChooser : Button
{
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis };

    /// <param name="menu">The entries, made when it opens.</param>
    public PlaceChooser(Func<IEnumerable<Control>> menu)
    {
        this.Themed("MatButton.Ghost");
        (HorizontalAlignment, VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        _name.Use(TextBlock.ForegroundProperty, "Mat.Text");
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _dot, _name, new MatIcon { Icon = "chevron-down", Size = 14 } } };
        Flyout = new MatFreshMenu(menu) { Placement = PlacementMode.Bottom };
    }

    protected override Type StyleKeyOverride => typeof(Button);

    public void Show(PlaceState place)
    {
        _dot.Use(Shape.FillProperty, place.Colour ?? "Mat.TextFaint");
        _name.Text = place.Words;
        ToolTip.SetTip(this, place.Detail);
        this.Named(F("{0}: anderen Ort wählen", "{0}: choose another place", place.Words));
    }
}

/// <summary>The same at the foot of the menu, one line for each place.</summary>
internal sealed class PlaceLine : Button
{
    private readonly MatIcon _icon = new() { Size = 18 };
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -2, -1) };
    private readonly TextBlock _name = new() { FontSize = MatTokens.Type.FsSm, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };

    public PlaceLine(Action open)
    {
        this.Themed("MatButton.Ghost");
        (HorizontalAlignment, HorizontalContentAlignment, Padding) = (HorizontalAlignment.Stretch, HorizontalAlignment.Left, new Thickness(8, 0));
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Children = { new Panel { Children = { _icon, _dot } }, _name } };
        Click += (_, _) => open();
    }

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>For tests.</summary>
    public string Words => _name.Text ?? "";

    /// <summary>In the folded menu only the icon and its dot are left.</summary>
    public bool IsFolded
    {
        set
        {
            _name.IsVisible = !value;
            HorizontalContentAlignment = value ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        }
    }

    public void Show(PlaceState place)
    {
        (_icon.Icon, _name.Text, _dot.IsVisible) = (place.Icon, place.Words, place.Colour is not null);
        if (place.Colour is { } colour) _dot.Use(Shape.FillProperty, colour);
        ToolTip.SetTip(this, place.Detail);
        this.Named(place.Words);
    }
}
