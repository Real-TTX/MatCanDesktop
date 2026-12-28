using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatCanDesktop.Core.Editor;
using MatDesktop;
using System.Text.Json;

namespace MatCanDesktop.Controls;

/// <summary>People and teams, or other things with a name (docs/HOST.md in MatCan, block <c>people</c>): one row each, or small ones beside each other.</summary>
internal sealed class PeopleList : ContentControl
{
    private readonly bool _isPressed, _isSmall;
    private readonly Panel _panel;
    private readonly List<(string Mark, EditorPerson Person, Control Row, MatChoiceBox? List)> _shown = [];

    /// <param name="look">press: each row is one button; chips: small ones, their button takes them away.</param>
    public PeopleList(string? look)
    {
        (_isPressed, _isSmall) = (look == "press", look == "chips");
        _panel = _isSmall ? new WrapPanel { ItemSpacing = 6, LineSpacing = 6 } : new StackPanel();
        Content = _panel;
        IsTabStop = false;
    }

    protected override Type StyleKeyOverride => typeof(ContentControl);

    /// <summary>For tests.</summary>
    internal IReadOnlyList<Control> Rows => [.. _shown.Select(one => one.Row)];

    /// <summary>Who, and which of the buttons or links of the row; null for the row itself.</summary>
    public event Action<string, string?>? Pressed;
    /// <summary>Something else was chosen at the end of a row.</summary>
    public event Action<string, string>? Chosen;

    public void Show(IReadOnlyList<EditorPerson> people)
    {
        var old = _shown.ToList();
        _shown.Clear();
        foreach (var person in people)
        {
            // The choice alone can change without a new row: it may have the keys.
            var mark = JsonSerializer.Serialize(person with { Value = null });
            var at = old.FindIndex(one => one.Mark == mark);
            if (at < 0) _shown.Add(Make(mark, person));
            else
            {
                _shown.Add(old[at] with { Person = person });
                old.RemoveAt(at);
            }
            _shown[^1].List?.Show(person.Value);
        }
        foreach (var one in old) _panel.Children.Remove(one.Row);
        for (var at = 0; at < _shown.Count; at++)
        {
            var row = _shown[at].Row;
            if (at < _panel.Children.Count && _panel.Children[at] == row) continue;
            _panel.Children.Remove(row);
            _panel.Children.Insert(at, row);
        }
    }

    private (string, EditorPerson, Control, MatChoiceBox?) Make(string mark, EditorPerson person)
    {
        if (_isSmall) return (mark, person, Small(person), null);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1, Children = { new TextBlock { Text = person.Title, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis }.Use(TextBlock.ForegroundProperty, "Mat.Text") } };
        List<EditorPart?> below = person.Detail is { Length: > 0 } detail ? [new EditorPart(detail, null)] : [];
        if (person.Link is { Length: > 0 } link) below.Add(new EditorPart(link, "link"));
        below.AddRange(person.Parts ?? []);
        if (below.Count > 0) words.Children.Add(Line(below, part => Pressed?.Invoke(person.Key, part), " · ", person.LinkTitle));
        if (person.Note is { Length: > 0 }) words.Children.Add(new TextBlock { Text = person.Note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm"));

        var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        MatChoiceBox? list = null;
        if (person.Options is { Count: > 0 } options)
        {
            list = new MatChoiceBox(T("Berechtigung von ", "Permission of ") + person.Title) { Height = 32, Width = 150, Focusable = true };
            list.Fill(options.OfType<MatChoice>());
            list.Chosen += value => Chosen?.Invoke(person.Key, value);
            end.Children.Add(list);
        }
        else if (person.Text is { Length: > 0 }) end.Children.Add(MatOptions.Words(person.Text).Use(TextBlock.ForegroundProperty, "Mat.TextMuted"));
        foreach (var button in person.Buttons?.OfType<EditorButton>() ?? []) end.Children.Add(Button(person, button));

        Grid.SetColumn(words, 1);
        Grid.SetColumn(end, 2);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12, MinHeight = 48, Children = { Face(person, 34), words, end } };
        if (!_isPressed) return (mark, person, row, list);
        var press = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 0), MinHeight = 0 }.Themed("MatButton.Ghost")
            .Named(string.Join(", ", new[] { person.Title, person.Detail, person.Text }.Where(text => !string.IsNullOrEmpty(text))));
        press.FontWeight = FontWeight.Normal;
        press.Click += (_, _) => Pressed?.Invoke(person.Key, null);
        press.KeyDown += (_, e) =>
        {
            var to = _shown.FindIndex(one => one.Row == press) + (e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0);
            if (e.Key is not (Key.Down or Key.Up) || to < 0 || to >= _shown.Count) return;
            _shown[to].Row.Focus(NavigationMethod.Directional);
            e.Handled = true;
        };
        return (mark, person, press, null);
    }

    private Border Small(EditorPerson person)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Face(person, 22), MatOptions.Words(person.Title ?? "") } };
        foreach (var button in person.Buttons?.OfType<EditorButton>() ?? [])
        {
            var node = Button(person, button);
            (node.Width, node.Height, node.CornerRadius) = (24, 24, new CornerRadius(12));
            line.Children.Add(node);
        }
        return new Border { Child = line, Height = 32, Padding = new Thickness(5, 0, 4, 0), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) }
            .Use(Border.BorderBrushProperty, "Mat.Border").Use(Border.BackgroundProperty, "Mat.Surface2");
    }

    private Button Button(EditorPerson person, EditorButton button)
    {
        var icon = button.Icon is { } name && OptionParts.HasIcon(name) ? name : null;
        var node = button.Text is { Length: > 0 } text ? new Button { Content = icon is null ? text : new MatIconLabel(icon, text), Padding = new Thickness(12, 0) } : Ui.IconButton(icon ?? "ellipsis", "");
        (node.MinHeight, node.Height, node.IsEnabled) = (0, 32, !button.Off);
        if (button.Main) node.Theme = Ui.Theme("MatButton.Primary");
        node.Named(button.Title ?? button.Text ?? "");
        ToolTip.SetTip(node, button.Title);
        node.Click += (_, _) => Pressed?.Invoke(person.Key, button.Key);
        return node;
    }

    /// <summary>The first letters of a name on its colour, or an icon.</summary>
    private static Border Face(EditorPerson person, double size)
    {
        var isOwn = Color.TryParse(person.Colour, out var colour);
        // A light colour of a team needs dark letters.
        IBrush? letters = !isOwn ? null : (0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B) > 160 ? new SolidColorBrush(Color.Parse("#14181f")) : Brushes.White;
        Control inside;
        if (person.Icon is { } icon && OptionParts.HasIcon(icon))
        {
            var drawing = new MatIcon { Icon = icon, Size = Math.Round(size * 0.5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (letters is null) drawing.Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
            else drawing.Foreground = letters;
            inside = drawing;
        }
        else inside = new TextBlock { Text = person.Initials, FontSize = Math.Round(size * 0.38), FontWeight = FontWeight.SemiBold, Foreground = letters ?? Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var face = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), VerticalAlignment = VerticalAlignment.Center, Child = inside };
        AutomationProperties.SetAccessibilityView(face, AccessibilityView.Raw);
        if (isOwn) face.Background = new SolidColorBrush(colour);
        else face.Use(Border.BackgroundProperty, "Mat.Surface3");
        return face;
    }

    /// <summary>Words of which some can be pressed.</summary>
    internal static TextBlock Line(IEnumerable<EditorPart?> parts, Action<string> press, string between = "", string? tip = null)
    {
        var words = new TextBlock { TextWrapping = TextWrapping.Wrap }.Themed("MatText.Muted").Use(TextBlock.FontSizeProperty, "Mat.FontSizeSm");
        foreach (var part in parts.OfType<EditorPart>())
        {
            if (words.Inlines!.Count > 0 && between.Length > 0) words.Inlines.Add(new Run(between));
            if (part.Link is not { } link)
            {
                words.Inlines.Add(new Run(part.Text));
                continue;
            }
            var button = Ui.Link(part.Text ?? "", () => press(link)).Use(TemplatedControl.FontSizeProperty, "Mat.FontSizeSm");
            (button.MinHeight, button.Padding) = (0, default);
            ToolTip.SetTip(button, tip);
            // On the line of the words around it.
            button.AttachedToVisualTree += (_, _) => TextBlock.SetBaselineOffset(button, new FormattedText("x", MatLanguage.Culture, FlowDirection.LeftToRight, new Typeface(button.FontFamily, weight: button.FontWeight), button.FontSize, null).Baseline);
            words.Inlines.Add(new InlineUIContainer(button) { BaselineAlignment = BaselineAlignment.Baseline });
        }
        return words;
    }
}
