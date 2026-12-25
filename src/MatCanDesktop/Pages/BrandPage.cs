using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatCan.Logic;
using MatCanDesktop.Controls;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>Colours, fonts and logos that every design can use. The editor offers them first.</summary>
internal sealed class BrandPage : Page
{
    private readonly WrapPanel _colours = new() { ItemSpacing = 10, LineSpacing = 10 };
    private readonly TilePanel _logos = new() { MinTileWidth = 150 };
    private readonly ContentControl _fonts = new();

    public BrandPage(MainWindow window) : base(window, T("Marke", "Brand"), T("Der Editor bietet dir diese Farben, Schriften und Logos zuerst an.", "The editor offers these colours, fonts and logos first."))
    {
        Frame.Body = MatPage.FormBody(new StackPanel
        {
            Spacing = 16,
            Children =
            {
                Section(T("Farben", "Colours"), isFirst: true), Ui.Card(_colours), Section(T("Schriften", "Fonts")), _fonts, Section("Logos"), _logos,
                new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Button("image", T("Logo hinzufügen", "Add logo"), () => _ = AddLogosAsync()) } }
            }
        }, 860);
    }

    public override void Refresh() => _ = TryAsync(async () =>
    {
        var library = Library;
        var (kit, families, logos) = await Task.Run(() =>
        {
            var brand = library.Brand.Read();
            return (brand, library.Fonts.All().Select(font => font.Family).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), brand.Logos.Select(library.Pictures.Find).OfType<AssetRow>().ToList());
        });
        ShowColours(kit);
        ShowFonts(kit, families);
        _logos.Children.Clear();
        _logos.Children.AddRange(logos.Select(logo => new Tile(logo.Name, logo.Extension.ToUpperInvariant(), new Picture(() => library.Pictures.Read(logo.Key), logo.Extension == "svg"), () => { },
            () => [Ui.MenuItem("trash", T("Aus der Marke nehmen", "Take out of the brand"), () => Change(brand => brand.Logos.Remove(logo.Key)))])));
    });

    /// <summary>Everything here is in force at once: there is no button to save.</summary>
    public Task Change(Action<BrandKit> change) => TryAsync(async () =>
    {
        var library = Library;
        await Task.Run(() =>
        {
            var kit = library.Brand.Read();
            change(kit);
            library.Brand.Write(kit);
        });
        Refresh();
    });

    private void ShowColours(BrandKit kit)
    {
        _colours.Children.Clear();
        foreach (var (colour, at) in kit.Colors.Select((colour, at) => (colour, at)))
        {
            var swatch = new Button { Width = 64, Height = 64, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.Parse(colour)), BorderThickness = new Thickness(1) }.Use(BorderBrushProperty, "Mat.Border").Named(F("Farbe {0}", "Colour {0}", colour));
            swatch.Flyout = Picker(colour, T("Übernehmen", "Apply"), chosen => Change(brand => brand.Colors[at] = chosen), () => Change(brand => brand.Colors.RemoveAt(at)));
            _colours.Children.Add(new StackPanel { Spacing = 4, Children = { swatch, new TextBlock { Text = colour, HorizontalAlignment = HorizontalAlignment.Center }.Themed("MatText.Faint") } });
        }
        if (kit.Colors.Count >= BrandLogic.MaxColors) return;
        var add = Ui.Button("palette", T("Farbe hinzufügen", "Add colour"), () => { });
        add.Flyout = Picker(App.Accent, T("Hinzufügen", "Add"), chosen => Change(brand => brand.Colors.Add(chosen)), null);
        _colours.Children.Add(add);
    }

    private static Flyout Picker(string colour, string confirm, Func<string, Task> use, Func<Task>? remove)
    {
        var view = new ColorView { Color = Color.Parse(colour), IsAlphaEnabled = false, IsAlphaVisible = false, IsColorPaletteVisible = false, Width = 300 };
        var flyout = new Flyout { Placement = PlacementMode.Bottom };
        var buttons = new MatActionBar { Children = { Ui.Button("check", confirm, () => { flyout.Hide(); _ = use($"#{view.Color.R:x2}{view.Color.G:x2}{view.Color.B:x2}"); }, isPrimary: true) } };
        if (remove is not null) buttons.Children.Add(Ui.Button("trash", T("Entfernen", "Remove"), () => { flyout.Hide(); _ = remove(); }));
        flyout.Content = new StackPanel { Spacing = 12, Children = { view, buttons } };
        return flyout;
    }

    private void ShowFonts(BrandKit kit, List<string> families)
    {
        List<string> choices = [T("Keine", "None"), .. families];
        MatSettingRow Row(string title, string? chosen, Action<BrandKit, string?> set)
        {
            var box = new ComboBox { ItemsSource = choices, SelectedIndex = Math.Max(0, choices.FindIndex(1, family => string.Equals(family, chosen, StringComparison.OrdinalIgnoreCase))), MinWidth = 220 }.Named(title);
            box.SelectionChanged += (_, _) => _ = Change(brand => set(brand, box.SelectedIndex > 0 ? choices[box.SelectedIndex] : null));
            return new MatSettingRow { Title = title, Content = box };
        }
        _fonts.Content = Rows(
            Row(T("Überschrift", "Heading"), kit.Fonts.Heading, (brand, family) => brand.Fonts.Heading = family), Row(T("Unterüberschrift", "Subheading"), kit.Fonts.Subheading, (brand, family) => brand.Fonts.Subheading = family),
            Row(T("Text", "Text"), kit.Fonts.Body, (brand, family) => brand.Fonts.Body = family),
            new MatSettingRow { Title = T("Eigene Schriften", "Your own fonts"), Description = "TTF, OTF, WOFF, WOFF2", Content = Ui.Button("font-colour", T("Schrift hinzufügen", "Add font"), () => _ = AddFontsAsync()) });
    }

    private Task AddFontsAsync() => TryAsync(async () =>
    {
        var files = await PickAsync(T("Schriften wählen", "Choose fonts"), true, "*.ttf", "*.otf", "*.woff", "*.woff2");
        var library = Library;
        var wrong = await Task.Run(() => files.Select(file => library.Fonts.Add(file.Name, file.Content)).FirstOrDefault(added => added.Error is not null));
        Refresh();
        if (wrong is not null) throw new BizException($"{wrong.FileName}: {wrong.Error}");
        if (files.Count > 0) Frame.Message.Show(T("Der Editor zeigt die Schrift beim nächsten Öffnen.", "The editor shows the font the next time it opens."), MatInfoSeverity.Success);
    });

    private Task AddLogosAsync() => TryAsync(async () =>
    {
        var files = await PickAsync(T("Logos wählen", "Choose logos"), true, "*.svg", "*.png", "*.jpg", "*.jpeg", "*.webp");
        if (files.Count == 0) return;
        var library = Library;
        var added = await Task.Run(() => files.Select(file => library.Pictures.Add(file.Name, file.Content, "Logos")).ToList());
        await Change(brand => brand.Logos.AddRange(added.Select(logo => logo.Asset?.Key).OfType<string>().Except(brand.Logos)));
        if (added.FirstOrDefault(logo => logo.Error is not null) is { } wrong) throw new BizException($"{wrong.FileName}: {wrong.Error}");
    });
}
