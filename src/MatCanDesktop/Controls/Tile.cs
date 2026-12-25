using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>A picture with a name below it: a design, a template, a format. A click opens it; a design can also be ticked and has a menu.</summary>
internal sealed class Tile : Button
{
    private static readonly Lazy<ControlTheme> Look = new(MakeLook);
    private readonly Panel _stage;
    private readonly CheckBox? _box;

    /// <param name="menu">The entries of its menu; made when it opens.</param>
    /// <param name="ticked">Told when somebody ticks it or takes the tick away; null for a tile that cannot be ticked.</param>
    public Tile(string name, string detail, Control picture, Action open, Func<IEnumerable<Control>>? menu = null, Action<bool>? ticked = null, bool isTicked = false)
    {
        Theme = Look.Value;
        (TileName, MakeMenu) = (name, menu);
        this.Named(detail.Length > 0 ? $"{name}, {detail}" : name);
        Click += (_, _) => open();
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        picture.VerticalAlignment = VerticalAlignment.Center;
        _stage = new Panel { Height = 150, Children = { new Border { Child = picture, Padding = new Thickness(12) } } };
        var title = Ui.Text(name, wraps: false);
        title.FontWeight = FontWeight.Medium;
        var words = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { title, Ui.Text(detail, "MatText.Faint", wraps: false) } };
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 9, 6, 9), Children = { words } };
        if (menu is not null)
        {
            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            flyout.Opening += (_, _) =>
            {
                flyout.Items.Clear();
                foreach (var entry in menu()) flyout.Items.Add(entry);
            };
            var more = Ui.IconButton("more-horizontal", T("Aktionen", "Actions"));
            more.Flyout = flyout;
            Grid.SetColumn(more, 1);
            foot.Children.Add(more);
            ContextRequested += (_, e) =>
            {
                flyout.ShowAt(more);
                e.Handled = true;
            };
        }
        if (ticked is not null)
        {
            _box = new CheckBox { IsChecked = isTicked, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 6, 0, 0), MinWidth = 0, Cursor = new Cursor(StandardCursorType.Arrow) }
                .Named(F("{0} auswählen", "Select {0}", name));
            _box.IsCheckedChanged += (_, _) => { ShowBox(); ticked(_box.IsChecked == true); };
            _stage.Children.Add(_box);
            ShowBox();
        }
        var top = new Border { Child = _stage, CornerRadius = new CornerRadius(9, 9, 0, 0), ClipToBounds = true }.Use(Border.BackgroundProperty, "Mat.Surface2");
        Content = new StackPanel { Children = { top, foot } };
    }

    /// <summary>For tests.</summary>
    public string TileName { get; }
    /// <summary>For tests.</summary>
    public Func<IEnumerable<Control>>? MakeMenu { get; }

    public double PictureHeight { set => _stage.Height = value; }

    /// <summary>The one of several that counts.</summary>
    public bool IsChosen { set => Classes.Set("chosen", value); }

    public bool? IsTicked { get => _box?.IsChecked; set { if (_box is not null) _box.IsChecked = value; } }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty || change.Property == IsKeyboardFocusWithinProperty) ShowBox();
    }

    /// <summary>The box takes no attention from the picture until somebody is there.</summary>
    private void ShowBox()
    {
        if (_box is not null) _box.Opacity = IsPointerOver || IsKeyboardFocusWithin || _box.IsChecked == true ? 1 : 0;
    }

    private static ControlTheme MakeLook()
    {
        static Setter Colour(AvaloniaProperty property, string key) => new(property, new DynamicResourceExtension(key));
        return new ControlTheme(typeof(Button))
        {
            Setters =
            {
                new Setter(TemplateProperty, new FuncControlTemplate<Button>((button, scope) => new Border
                {
                    CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                    [!Border.BackgroundProperty] = button[!BackgroundProperty], [!Border.BorderBrushProperty] = button[!BorderBrushProperty], [!Border.BoxShadowProperty] = button[!Border.BoxShadowProperty],
                    Child = new ContentPresenter { Name = "PART_ContentPresenter", [!ContentPresenter.ContentProperty] = button[!ContentProperty] }.RegisterInNameScope(scope)
                })),
                Colour(BackgroundProperty, "Mat.Surface"), Colour(BorderBrushProperty, "Mat.Border"), Colour(ForegroundProperty, "Mat.Text"),
                new Setter(CursorProperty, new Cursor(StandardCursorType.Hand)), new Setter(FocusAdornerProperty, null),
                new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Stretch), new Setter(VerticalAlignmentProperty, VerticalAlignment.Stretch)
            },
            Children =
            {
                new Style(tile => tile.Nesting().Class(":pointerover")) { Setters = { Colour(BorderBrushProperty, "Mat.BorderStrong") } },
                new Style(tile => tile.Nesting().Class("chosen")) { Setters = { Colour(BorderBrushProperty, "Mat.Accent") } },
                new Style(tile => tile.Nesting().Class(":focus-visible")) { Setters = { Colour(BorderBrushProperty, "Mat.Accent"), new Setter(Border.BoxShadowProperty, BoxShadows.Parse("0 0 0 2 #661fb3d6")) } }
            }
        };
    }
}

/// <summary>A sheet in the proportions of a format, with a sign on it.</summary>
internal sealed class FormatPicture : Border
{
    /// <summary>How high a tile is for it.</summary>
    public const double Stage = 92;
    private const double Longest = 64;

    public FormatPicture(double width, double height, string icon)
    {
        var scale = Longest / Math.Max(width, height);
        // A strip stays high enough for its sign.
        (Width, Height) = (Math.Max(26, width * scale), Math.Max(26, height * scale));
        CornerRadius = new CornerRadius(4);
        BoxShadow = BoxShadows.Parse("0 2 7 0 #22000000");
        Child = new MatIcon { Icon = icon, Size = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.AccentText");
        this.Use(BackgroundProperty, "Mat.Surface");
    }

    /// <summary>The signs of MatCan's own set ("dt:tags") as the ones this program has.</summary>
    public static string IconOf(string icon) => icon switch
    {
        "dt:tags" => "tag",
        "dt:rectangle-horizontal" => "minus",
        "dt:square" => "table",
        _ => icon
    };
}
