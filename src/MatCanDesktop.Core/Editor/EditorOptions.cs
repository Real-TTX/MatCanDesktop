using System.Text.Json;
using MatDesktop;

namespace MatCanDesktop.Core.Editor;

/// <summary>The row of options of the open design as the page describes it (docs/HOST.md in MatCan, "The row of options"): what stands in it, and what has opened from it.</summary>
/// <param name="N">The last order the page has carried out.</param>
/// <param name="Kind">What is chosen: page, text, image …</param>
/// <param name="Mode">Only this counts now (cropping).</param>
/// <param name="Row">From left to right; null is a line between two groups.</param>
/// <param name="Leave">The keys of those that go into "Mehr" when the row is too narrow, the first one first.</param>
/// <param name="Rest">What is always in "Mehr".</param>
public sealed record EditorOptions(int N, string? Kind, bool Mode, IReadOnlyList<EditorControl?>? Row, IReadOnlyList<string>? Leave, IReadOnlyList<EditorControl?>? Rest, EditorForm? Form, EditorMenu? Menu);

/// <param name="Key">What it is called in an order.</param>
/// <param name="Kind">button, colour, font, size, slider, input, slots, title, note, status. A page may be newer than the program: what it does not know becomes a button.</param>
/// <param name="Word">Beside the icon in "Mehr".</param>
/// <param name="Text">Beside the icon on the row; null for an icon alone.</param>
/// <param name="Opens">A flyout or a menu follows.</param>
/// <param name="On">"true", "false", "mixed", or null for one that cannot be on.</param>
/// <param name="Main">The one that counts most.</param>
/// <param name="Glyph">Of a colour: a letter instead of the icon.</param>
/// <param name="Picture">Of a font: its name in its own letters.</param>
/// <param name="Mixed">Of a size: several texts have different ones, this is the smallest.</param>
/// <param name="Options">Of a size: the usual ones.</param>
/// <param name="Less">What the button is called that makes it smaller.</param>
/// <param name="More">What the button is called that makes it larger.</param>
public sealed record EditorControl(string Key, string? Kind, string? Label, string? Title, string? Icon, string? Word, string? Text, bool Opens, bool Chevron, string? On, bool Off, bool Hidden, bool Main, JsonElement Value = default,
    double Min = 0, double Max = 0, double Step = 1, int Digits = 0, string? Unit = null, string? Placeholder = null, int Most = 0, string? Glyph = null, string? Picture = null, bool Mixed = false, IReadOnlyList<double>? Options = null,
    string? Less = null, string? More = null, IReadOnlyList<EditorSlot?>? Slots = null)
{
    /// <summary>Its words, whatever it has of them.</summary>
    public string Name => Title is { Length: > 0 } title ? title : Label is { Length: > 0 } label ? label : Key;
}

/// <summary>A place of a strip of pictures.</summary>
/// <param name="More">What the button for its menu is called.</param>
/// <param name="Picture">Null for a place that is empty or filled by a field: it has an icon.</param>
public sealed record EditorSlot(string? Title, string? More, string? Icon, string? Picture, bool Off);

/// <summary>The flyout that is open.</summary>
/// <param name="Key">Of the control it belongs to.</param>
/// <param name="Values">What stands in the fields, by their keys.</param>
/// <param name="Hidden">The keys of the fields that have no use now.</param>
/// <param name="Off">The keys of the fields nobody can change now.</param>
public sealed record EditorForm(string Id, string? Key, string? Title, double Width, IReadOnlyList<MatField?>? Fields, IReadOnlyDictionary<string, JsonElement>? Values, IReadOnlyList<string>? Hidden, IReadOnlyList<string>? Off);

/// <summary>The menu that is open.</summary>
public sealed record EditorMenu(string Id, string? Key, IReadOnlyList<EditorEntry?>? Items);

/// <param name="Reason">Why it is off, as a sentence.</param>
/// <param name="Items">The menu below it.</param>
public sealed record EditorEntry(string? Label, bool Header, string? Icon, bool Checked, bool Disabled, string? Reason, bool Danger, IReadOnlyList<EditorEntry?>? Items, string? Shortcut = null);

/// <summary>An order for the row of options, in the words of docs/HOST.md.</summary>
public sealed record OptionOrder(int N, string Do, string? Key = null, string? Part = null, double? X = null, double? Width = null, string? Form = null, object? Value = null, bool? Moving = null, string? Id = null, IReadOnlyList<int>? At = null);
