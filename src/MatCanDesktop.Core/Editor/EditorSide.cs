using System.Text.Json;
using MatDesktop;

namespace MatCanDesktop.Core.Editor;

/// <summary>The column at the left of the open design as the page describes it (docs/HOST.md in MatCan, "The column"): the areas and what is in the open one.</summary>
/// <param name="N">The last order the page has carried out.</param>
/// <param name="Same">Nothing but <paramref name="N"/> has changed.</param>
/// <param name="Current">The area that is open.</param>
/// <param name="Off">The page has a question open: nothing here can be used.</param>
/// <param name="Panel">What is in the area; null when it is closed.</param>
public sealed record EditorSide(int N, bool Same, IReadOnlyList<EditorArea?>? Areas, string? Current, bool Off, EditorPanel? Panel);

/// <param name="Badge">A number at its corner.</param>
/// <param name="Accent">The number is news, not a warning.</param>
public sealed record EditorArea(string Id, string? Label, string? Title, string? Icon, bool Hidden, string? Badge, bool Accent);

/// <param name="Back">It lies above an area, with a way back.</param>
/// <param name="IsPage">The page draws it itself, beside the areas.</param>
/// <param name="Place">Another one begins at the top.</param>
public sealed record EditorPanel(string Id, string? Title, bool Back, bool IsPage, string? Place, EditorFields? Form, IReadOnlyList<EditorBlock?>? Blocks);

/// <summary>The fields of a panel, as in <see cref="EditorForm"/>.</summary>
public sealed record EditorFields(IReadOnlyList<MatField?>? Fields, IReadOnlyDictionary<string, JsonElement>? Values, IReadOnlyList<string>? Hidden, IReadOnlyList<string>? Off);

/// <summary>Something in an area, one below the other.</summary>
/// <param name="Key">What it is called in an order.</param>
/// <param name="Kind">search, chips, list, heading, back, button, hint, icon, drop, colours, tiles. What the program does not know is left out.</param>
/// <param name="Label">What a press does, for those who cannot see it.</param>
/// <param name="Action">Words at the end of a heading that can be pressed.</param>
/// <param name="Pair">Two of them stand beside each other.</param>
/// <param name="Columns">Of tiles.</param>
/// <param name="Look">Of tiles: paper, icon, media, template, combo, row.</param>
/// <param name="Turns">Of tiles: the dots turn the tile, else they open the variants.</param>
/// <param name="More">Of tiles: there are more of them.</param>
public sealed record EditorBlock(string Key, string Kind, string? Title = null, string? Text = null, string? Detail = null, string? Label = null, string? Action = null, string? Icon = null, JsonElement Value = default,
    IReadOnlyList<MatChoice?>? Options = null, bool Pair = false, bool Small = false, bool Centred = false, bool Main = false, bool Quiet = false, bool Off = false, IReadOnlyList<EditorPart?>? Parts = null,
    IReadOnlyList<EditorColour?>? Colours = null, int Columns = 0, string? Look = null, bool Turns = false, bool More = false, IReadOnlyList<EditorTile?>? Items = null)
{
    /// <summary>Two lists the window draws beside each other; the page never says that.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<EditorBlock>? Pairs { get; init; }
}

/// <param name="Link">It can be pressed.</param>
public sealed record EditorPart(string? Text, string? Link);

/// <param name="Key">The colour.</param>
public sealed record EditorColour(string Key, string? Title);

/// <param name="Picture">Its name (<see cref="PageService.AskForPicture"/>).</param>
/// <param name="Mask">Only the shape of the picture counts.</param>
/// <param name="Dark">On a dark ground.</param>
/// <param name="Ratio">Width by height of a combination.</param>
/// <param name="Height">Of the picture of a row.</param>
/// <param name="Busy">The page is getting it.</param>
/// <param name="Variants">The same in other colours or shapes.</param>
/// <param name="Current">Which of them is shown.</param>
public sealed record EditorTile(string Key, string? Title = null, string? Label = null, string? Detail = null, string? Picture = null, bool Mask = false, string? Icon = null, bool Dark = false, double Ratio = 0, double Height = 0,
    bool Off = false, bool Busy = false, IReadOnlyList<EditorVariant?>? Variants = null, int Current = 0);

/// <param name="Colours">Of its dot: one, or a few beside each other; none for a dot that is only on or off.</param>
public sealed record EditorVariant(string Key, string? Title, string? Picture, bool Dark, IReadOnlyList<string>? Colours);

/// <summary>An order for the column, in the words of docs/HOST.md.</summary>
public sealed record SideOrder(int N, string Do, string? Id = null, string? Key = null, string? Item = null, string? Part = null, string? Form = null, object? Value = null, bool? Moving = null, string? Phase = null, double? X = null, double? Y = null);
