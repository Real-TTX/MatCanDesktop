using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MatCan.Core.Documents;
using MatCan.Logic;
using MatCanDesktop.Controls;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>The templates of MatCan by occasion and format.</summary>
internal sealed class TemplatesPage : Page
{
    private readonly TextBox _search = new TextBox { Width = 260, Watermark = T("Vorlagen suchen", "Search templates") }.Themed("MatSearchBox").Named(T("Vorlagen suchen", "Search templates"));
    private readonly ComboBox _format = new ComboBox { MinWidth = 200 }.Named(T("Format", "Format"));
    private readonly WrapPanel _occasions = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly TileList _list = new();
    private string? _occasion;
    private IReadOnlyList<string?> _formats = [null];
    private bool _isFilling;

    public TemplatesPage(MainWindow window) : base(window, T("Vorlagen", "Templates"))
    {
        Frame.SetToolbar(new StackPanel { Spacing = 12, Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _search, _format } }, _occasions } });
        _search.TextChanged += (_, _) => ShowTemplates(isFresh: true);
        _format.SelectionChanged += (_, _) => { if (!_isFilling) ShowTemplates(isFresh: true); };
        ShowTemplates(isFresh: true);
    }

    public override TextBox Search => _search;
    public IReadOnlyList<Tile> Tiles => [.. _list.Tiles.OfType<Tile>()];

    public void Choose(string? occasion)
    {
        _occasion = occasion;
        ShowTemplates(isFresh: true);
    }

    private void ShowTemplates(bool isFresh)
    {
        var templates = Window.Core.Templates;
        var gallery = templates.Gallery(new TemplateFilter(_occasion, _formats.ElementAtOrDefault(_format.SelectedIndex), _search.Text), 0, int.MaxValue);
        _occasions.Children.Clear();
        List<(string? Key, string Name)> occasions = [(null, T("Alle", "All")), .. gallery.Occasions.Select(occasion => ((string?)occasion.Key, $"{Names.OfOccasion(occasion)} ({occasion.Count})"))];
        _occasions.Children.AddRange(occasions.Select(entry =>
        {
            // A label of the kit in a button: the button itself shows only that it is pressed or has the focus.
            var label = new Border { Padding = new Thickness(12, 5), Child = new TextBlock { Text = entry.Name } }.Themed(entry.Key == _occasion ? "MatBadge.Soft" : "MatBadge.Count");
            var chip = new Button { Content = label, Padding = new Thickness(0), MinHeight = 0, CornerRadius = new CornerRadius(999) }.Themed("MatButton.Icon").Named(entry.Name);
            (chip.Width, chip.Height) = (double.NaN, double.NaN);
            chip.Click += (_, _) => Choose(entry.Key);
            return chip;
        }));
        FillFormats(gallery);
        Frame.Subtitle = gallery.Families.Count == 1 ? T("1 Vorlage", "1 template") : F("{0} Vorlagen", "{0} templates", gallery.Families.Count);
        if (gallery.Families.Count == 0) Frame.Body = new MatEmptyState("search", T("Nichts gefunden", "Nothing found"), T("Versuche ein anderes Wort oder einen anderen Anlass.", "Try another word or another occasion."));
        else
        {
            Frame.Body = _list;
            _list.Show(gallery.Families, family => TileOf(Window, family), isFresh);
        }
    }

    private void FillFormats(TemplateGallery gallery)
    {
        _isFilling = true;
        var chosen = _formats.ElementAtOrDefault(_format.SelectedIndex);
        _formats = [null, .. gallery.Formats.Select(format => format.Key)];
        _format.ItemsSource = new[] { T("Alle Formate", "All formats") }.Concat(gallery.Formats.Select(format => $"{(FormatPresets.Find(format.Key) is { } preset ? Names.Of(preset) : format.Name)} ({format.Count})")).ToList();
        _format.SelectedIndex = Math.Max(0, _formats.ToList().IndexOf(chosen));
        _isFilling = false;
    }

    public static Tile TileOf(MainWindow window, TemplateFamilyRow family) => new(family.Name, DetailOf(family), PictureOf(window, family.Shown.Id), () => window.Show(new TemplatePage(window, family)));

    private static string DetailOf(TemplateFamilyRow family) => family.Variants.Count == 1 ? NameOf(family.First) : F("{0} Varianten", "{0} variants", family.Variants.Count);
    internal static string NameOf(DesignRow template) => FormatPresets.Find(template.TemplateFormat) is { } format ? Names.Of(format) : Names.Size(template.Width, template.Height, template.Unit);
    internal static Picture PictureOf(MainWindow window, long template) => new(() => window.Core.Templates.PreviewOf(template));
}

/// <summary>One template in all of its formats.</summary>
internal sealed class TemplatePage : Page
{
    private readonly TemplateFamilyRow _family;
    private readonly ContentControl _picture = new() { HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TilePanel _variants = new() { MinTileWidth = 170 };
    private readonly TargetChooser _target;
    private DesignRow _chosen;

    public TemplatePage(MainWindow window, TemplateFamilyRow family) : base(window, family.Name, family.Occasion is { } occasion ? Names.Of(occasion) : null)
    {
        (_family, _chosen) = (family, family.Shown);
        Frame.AddHeaderButton(_target = new TargetChooser(window));
        Frame.AddHeaderButton(Ui.Button("back", T("Zurück", "Back"), () => _ = Window.GoAsync(MainWindow.Place.Templates)));
        Frame.AddHeaderButton(Ui.Button("edit", T("Diese Vorlage verwenden", "Use this template"), Use, isPrimary: true));
        var body = new StackPanel { Spacing = 22, Children = { new Border { Height = 380, CornerRadius = new CornerRadius(10), Padding = new Thickness(24), Child = _picture }.Use(Border.BackgroundProperty, "Mat.Surface2") } };
        if (family.Variants.Count > 1)
        {
            body.Children.Add(Section(T("Varianten", "Variants"), isFirst: true));
            body.Children.Add(_variants);
        }
        Frame.Body = MatPage.FormBody(body, 1000);
        Choose(_chosen);
    }

    public void Use() => _ = TryAsync(() => Window.UseTemplateAsync(_chosen.Id, _target.Chosen));

    /// <summary>"Geburtstagskarte – Modern" is "Modern" below the title.</summary>
    private string NameOf(DesignRow variant) => variant.Name.StartsWith(_family.Name, StringComparison.Ordinal) && variant.Name[_family.Name.Length..].TrimStart(' ', '–') is { Length: > 0 } rest ? rest : variant.Name;

    private void Choose(DesignRow template)
    {
        _chosen = template;
        _picture.Content = TemplatesPage.PictureOf(Window, template.Id);
        _variants.Children.Clear();
        _variants.Children.AddRange(_family.Variants.Select(variant => new Tile(NameOf(variant), TemplatesPage.NameOf(variant), TemplatesPage.PictureOf(Window, variant.Id), () => Choose(variant)) { IsChosen = variant.Id == _chosen.Id }));
    }
}
