using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using MatCanDesktop.Core.Editor;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>Draws the controls of the row of options, for the row and for its "Mehr". It knows nothing of the order they stand in and of what opens from them: that is <see cref="OptionRow"/>.</summary>
internal sealed class OptionParts(MatPictures pictures)
{
    /// <summary>A control as it stands there.</summary>
    /// <param name="Mark">Two with the same mark are the same control: it is only filled anew.</param>
    /// <param name="Show">Everything that may change of it.</param>
    internal sealed record Part(string Mark, Control Node, Action<EditorControl> Show)
    {
        /// <summary>As the page has described it last; null for a line between two groups.</summary>
        public EditorControl? Control { get; set; }
    }

    private const double Height = 32;

    /// <summary>A button was pressed: of which control, which part of it, and the button.</summary>
    public event Action<EditorControl, string?, Control>? Pressed;
    /// <summary>A value has changed; true while it still moves.</summary>
    public event Action<EditorControl, object?, bool>? Filled;
    /// <summary>Somebody has begun to type or is done with it.</summary>
    public event Action? KeysChanged;

    /// <summary>What cannot change without another control being drawn.</summary>
    /// <param name="isInMore">With its words, one below the other.</param>
    public static string MarkOf(EditorControl? control, bool isInMore) => control is null ? "|" : string.Join('\n', isInMore, control.Key, control.Kind, control.Icon, control.Text is null, control.Word, control.Opens, control.Chevron, control.On is null, control.Main, control.Glyph,
        control.Name, control.Min.ToString(CultureInfo.InvariantCulture), control.Max.ToString(CultureInfo.InvariantCulture), control.Step.ToString(CultureInfo.InvariantCulture), control.Digits, control.Unit, control.Placeholder, control.Most, control.Less, control.More,
        string.Join(' ', control.Options ?? []), string.Join('\t', control.Slots?.Select(slot => $"{slot?.Title}\t{slot?.More}\t{slot?.Icon}\t{slot?.Picture}") ?? []));

    public Part Make(EditorControl? control, bool isInMore)
    {
        var mark = MarkOf(control, isInMore);
        if (control is null) return new Part(mark, isInMore ? new Separator { Margin = new Thickness(0, 4) } : MatOptions.Line(), _ => { });
        var part = control.Kind switch
        {
            "size" => Size(mark, control),
            "slider" when control.Max > control.Min && control.Step > 0 => Slider(mark, control, isInMore),
            "input" => Input(mark, control),
            "slots" when control.Slots is not null => Slots(mark, control),
            "title" or "note" or "status" => Words(mark, control),
            _ => Button(mark, control, isInMore)
        };
        Fill(part, control);
        // In "Mehr" what is no button has its name above it, as in a form.
        if (!isInMore || part.Node is Button || control.Kind is "title" or "note" or "status") return part;
        var named = new Part(mark, new StackPanel { Spacing = 4, Margin = new Thickness(8, 4), Children = { MatOptions.Words(control.Word is { Length: > 0 } word ? word : control.Name), part.Node } }, part.Show);
        Fill(named, control);
        return named;
    }

    public static void Fill(Part part, EditorControl control)
    {
        part.Control = control;
        part.Node.IsVisible = !control.Hidden;
        part.Node.IsEnabled = !control.Off;
        part.Show(control);
    }

    // ---------------------------------------------------------------------------------------- buttons

    private Part Button(string mark, EditorControl control, bool isInMore)
    {
        var icon = control.Icon is { Length: > 0 } name && HasIcon(name) ? name : null;
        var words = isInMore ? control.Word is { Length: > 0 } word ? word : control.Name : control.Text;
        // An icon of a later page this program does not have: its words say what it is.
        if (icon is null && words is null && control.Kind is not ("colour" or "font")) words = control.Word is { Length: > 0 } other ? other : control.Name;

        var face = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        MatColorChip? chip = null;
        MatPicture? family = null;
        TextBlock? text = null;
        if (control.Kind == "colour")
        {
            var mark1 = control.Glyph is { Length: > 0 } glyph && !isInMore
                ? new TextBlock { Text = glyph, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, LineHeight = 17 }
                : words is null && icon is not null ? new MatIcon { Icon = icon, Size = 15, HorizontalAlignment = HorizontalAlignment.Center } : (Control?)null;
            chip = mark1 is null ? new MatColorChip { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center } : new MatColorChip { Width = 18, Height = 5, CornerRadius = new CornerRadius(2.5) };
            face.Children.Add(mark1 is null ? chip : new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { mark1, chip } });
        }
        else if (control.Kind == "font" && !isInMore) face.Children.Add(family = new MatPicture(pictures, 26) { Width = 118, VerticalAlignment = VerticalAlignment.Center });
        else if (icon is not null) face.Children.Add(new MatIcon { Icon = icon, Size = 17, VerticalAlignment = VerticalAlignment.Center });
        if (words is not null)
        {
            text = new TextBlock { Text = words, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            // In a list all have the same weight, whatever kind of button it is.
            if (isInMore) text.FontWeight = FontWeight.Normal;
            face.Children.Add(text);
        }
        var opens = control.Chevron || (isInMore && control.Opens);
        if (opens && !isInMore) face.Children.Add(new MatIcon { Icon = "chevron-down", Size = 13, VerticalAlignment = VerticalAlignment.Center });

        Button button = control.On is null ? new Button() : new ToggleButton();
        var isBare = face.Children.Count == 1 && text is null && family is null;
        (button.Height, button.MinHeight, button.MinWidth, button.Focusable, button.VerticalAlignment, button.VerticalContentAlignment) = (Height, 0, Height, isInMore, VerticalAlignment.Center, VerticalAlignment.Center);
        button.Padding = new Thickness(isBare ? 0 : words is null || control.Kind == "colour" ? 8 : 10, 0);
        button.HorizontalContentAlignment = isInMore ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        if (isInMore)
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Content = opens ? Beside(face, new MatIcon { Icon = "chevron-right", Size = 13, VerticalAlignment = VerticalAlignment.Center }) : face;
        }
        else button.Content = face;
        button.Theme = Ui.Theme(control.On is not null ? "MatRibbon.Toggle" : control is { Main: true, Opens: false } && !isInMore ? "MatButton.Primary" : "MatButton.Ghost");
        if (control is not { Main: true, Opens: false } || isInMore) button.Use(TemplatedControl.ForegroundProperty, "Mat.Text");
        button.Named(control.Name);
        ToolTip.SetTip(button, control.Name);
        button.Click += (_, _) => Press(button, control, null);
        return new Part(mark, button, now =>
        {
            if (button is ToggleButton toggle)
            {
                toggle.IsChecked = now.On == "true";
                // Some of what is chosen has it, some has not.
                if (now.On == "mixed") toggle.Use(TemplatedControl.BackgroundProperty, "Mat.AccentSoft"); else toggle.ClearValue(TemplatedControl.BackgroundProperty);
                if (now.On == "true") toggle.Use(TemplatedControl.ForegroundProperty, "Mat.AccentText"); else toggle.Use(TemplatedControl.ForegroundProperty, "Mat.Text");
            }
            if (text is not null && !isInMore && now.Text is not null) text.Text = now.Text;
            chip?.Show(MatFormView.ColorOf(now.Value.ValueKind == JsonValueKind.Undefined ? null : now.Value));
            family?.Show(now.Picture, MatFormView.TextOf(now.Value) ?? "");
        });
    }

    private static Grid Beside(Control first, Control last)
    {
        Grid.SetColumn(last, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { first, last } };
    }

    /// <summary>The control may have been described anew since it was drawn; its key is the same.</summary>
    private void Press(Control at, EditorControl control, string? part) => Pressed?.Invoke(control, part, at);

    // ---------------------------------------------------------------------------------------- values

    private Part Size(string mark, EditorControl control)
    {
        var field = new MatField("number", control.Label ?? "", control.Key, control.Min, control.Max > control.Min ? control.Max : 1000, control.Step > 0 ? control.Step : 1, Digits: control.Digits, Title: control.Name);
        var number = new MatNumberField(field) { Width = 46, BorderThickness = default, Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = default };
        number.Changed += (value, isMoving) => Filled?.Invoke(control, value, isMoving);
        number.Typing += () => KeysChanged?.Invoke();
        Button Step(string icon, string? name, string part)
        {
            var button = Small(MatOptions.IconButton(icon, name ?? control.Name), 26);
            button.Click += (_, _) => Press(button, control, part);
            return button;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { Step("minus", control.Less, "less"), number } };
        if (control.Options is { Count: > 0 } usual)
        {
            var list = Small(MatOptions.IconButton("chevron-down", control.Name), 18);
            var menu = new MatFreshMenu(() => usual.Select(size =>
            {
                var item = new MenuItem { Header = size.ToString("0.##", MatLanguage.Culture) };
                item.Click += (_, _) => Filled?.Invoke(control, size, false);
                return (Control)item;
            })) { Placement = PlacementMode.BottomEdgeAlignedRight };
            list.Flyout = menu;
            menu.Closed += (_, _) => KeysChanged?.Invoke();
            row.Children.Add(list);
        }
        row.Children.Add(Step("plus", control.More, "more"));
        var frame = new Border { Height = Height, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Child = row }.Use(Border.BorderBrushProperty, "Mat.Border");
        AutomationProperties.SetName(frame, control.Name);
        return new Part(mark, frame, now => number.Show(MatFormView.NumberOf(Some(now)) ?? 0, now.Mixed));
    }

    private static Button Small(Button button, double width)
    {
        (button.Width, button.Height, button.MinWidth) = (width, 30, 0);
        if (button.Content is MatIcon icon) icon.Size = width < 20 ? 12 : 15;
        return button;
    }

    private Part Slider(string mark, EditorControl control, bool isInMore)
    {
        var field = new MatField("slider", control.Label ?? "", control.Key, control.Min, control.Max, control.Step, control.Unit ?? "", Digits: control.Digits);
        var slider = new MatValueSlider { Width = isInMore ? 190 : 150, Height = 24, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Origin = field is { Min: < 0, Max: > 0 } ? field.PlaceOf(0) : 0 };
        AutomationProperties.SetName(slider, control.Name);
        ToolTip.SetTip(slider, control.Name);
        var value = MatOptions.Words("", isStrong: true);
        (value.Width, value.TextAlignment) = (48, TextAlignment.Right);
        slider.Moved += isMoving =>
        {
            var now = field.ValueAt(slider.Value);
            value.Text = field.Write(now);
            Filled?.Invoke(control, now, isMoving);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { slider, value } };
        if (!isInMore && control.Text is not null) row.Children.Insert(0, MatOptions.Words(control.Text));
        return new Part(mark, row, now =>
        {
            if (slider.IsHeld || MatFormView.NumberOf(Some(now)) is not { } number) return;
            slider.Value = field.PlaceOf(number);
            value.Text = field.Write(number);
        });
    }

    private Part Input(string mark, EditorControl control)
    {
        var text = new MatTextField(control.Name, control.Most > 0 ? control.Most : 2000, control.Placeholder) { Width = 220, Height = Height, MinHeight = 0, Padding = new Thickness(10, 0), VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(text, control.Name);
        var isChanged = false;
        text.Changed += value =>
        {
            isChanged = true;
            Filled?.Invoke(control, value, true);
        };
        text.GotFocus += (_, _) => KeysChanged?.Invoke();
        text.LostFocus += (_, _) =>
        {
            if (isChanged) Filled?.Invoke(control, text.Text ?? "", false);
            isChanged = false;
            KeysChanged?.Invoke();
        };
        text.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            TopLevel.GetTopLevel(text)?.FocusManager?.ClearFocus();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        return new Part(mark, text, now => text.Show(MatFormView.TextOf(Some(now)) ?? ""));
    }

    private static JsonElement? Some(EditorControl control) => control.Value.ValueKind == JsonValueKind.Undefined ? null : control.Value;

    // ---------------------------------------------------------------------------------------- the rest

    private Part Slots(string mark, EditorControl control)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var all = new List<Button>();
        for (var at = 0; at < control.Slots!.Count; at++)
        {
            if (control.Slots[at] is not { } slot) continue;
            var number = at.ToString(CultureInfo.InvariantCulture);
            Control face = new MatIcon { Icon = slot.Icon is { } icon && HasIcon(icon) ? icon : "image", Size = 15 };
            if (slot.Picture is { } name)
            {
                var picture = new MatPicture(pictures, 28, 28);
                picture.Show(name);
                face = picture;
            }
            var place = new Button { Content = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = face }, Width = 32, Height = Height, MinHeight = 0, MinWidth = 0, Padding = default, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }
                .Use(TemplatedControl.BorderBrushProperty, "Mat.Border").Named(slot.Title ?? control.Name);
            ToolTip.SetTip(place, slot.Title);
            place.Click += (_, _) => Press(place, control, number);
            var more = Small(MatOptions.IconButton("chevron-down", slot.More ?? control.Name), 18);
            more.Click += (_, _) => Press(more, control, number + ":menu");
            all.Add(place);
            row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { place, more } });
        }
        return new Part(mark, row, now =>
        {
            foreach (var (place, slot) in all.Zip(now.Slots?.Where(slot => slot is not null) ?? [])) place.IsEnabled = !slot!.Off;
        });
    }

    private static Part Words(string mark, EditorControl control)
    {
        var words = MatOptions.Words("", isStrong: control.Kind == "title");
        if (control.Kind != "status") return new Part(mark, words, now => words.Text = now.Text);
        words.MaxWidth = 320;
        words.Use(TextBlock.ForegroundProperty, "Mat.WarningText");
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { new MatIcon { Icon = "alert", Size = 15, VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.WarningText"), words } };
        return new Part(mark, row, now =>
        {
            words.Text = now.Text;
            ToolTip.SetTip(row, now.Text);
        });
    }

    /// <summary>The entries of a menu of the page.</summary>
    /// <param name="choose">Where the chosen one stands, menu by menu.</param>
    internal static IEnumerable<Control> Entries(IReadOnlyList<EditorEntry?> entries, Action<int[]> choose, int[]? above = null)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i] is not { } entry)
            {
                yield return new Separator();
                continue;
            }
            int[] at = [.. above ?? [], i];
            if (entry.Header)
            {
                yield return new MenuItem { Header = MatOptions.Words(entry.Label ?? ""), IsHitTestVisible = false, Focusable = false };
                continue;
            }
            var item = new MenuItem { Header = entry.Label, IsEnabled = !entry.Disabled };
            var icon = entry.Checked ? "check" : entry.Icon;
            if (icon is not null && HasIcon(icon)) item.Icon = new MatIcon { Icon = icon, Size = 16 };
            if (entry.Danger) item.Use(TemplatedControl.ForegroundProperty, "Mat.Danger");
            // The page hears the key; here it is only named.
            if (entry.Shortcut is { Length: > 0 } shortcut)
            {
                var words = new TextBlock { Text = entry.Label, VerticalAlignment = VerticalAlignment.Center };
                var keys = MatOptions.Words(shortcut);
                (keys.HorizontalAlignment, keys.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Center);
                if (entry.Disabled) keys.Opacity = 0.5;
                Grid.SetColumn(keys, 1);
                item.Header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 28, Children = { words, keys } };
                AutomationProperties.SetName(item, entry.Label ?? "");
            }
            if (entry.Reason is { Length: > 0 } reason)
            {
                ToolTip.SetTip(item, reason);
                ToolTip.SetShowOnDisabled(item, true);
            }
            if (entry.Items is { } below) item.ItemsSource = Entries(below, choose, at).ToList();
            else item.Click += (_, _) => choose(at);
            yield return item;
        }
    }

    internal static bool HasIcon(string icon) => Application.Current!.TryGetResource("MatIcon." + icon, null, out _);
}
