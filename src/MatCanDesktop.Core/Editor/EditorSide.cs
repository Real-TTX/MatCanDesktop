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
/// <param name="Kind">search, chips, list, heading, back, button, hint, icon, drop, colours, tiles, layers, step, buttons, form, picture, card, alert, people, copy, text. What the program does not know is left out.</param>
/// <param name="Label">What a press does, for those who cannot see it; above a list or below the title of a card its words.</param>
/// <param name="Action">Words at the end of a heading that can be pressed.</param>
/// <param name="Pair">Two of them stand beside each other.</param>
/// <param name="Columns">Of tiles.</param>
/// <param name="Look">Of tiles: paper, icon, media, template, combo, row, sample. Of people: press, chips or null.</param>
/// <param name="Turns">Of tiles: the dots turn the tile, else they open the variants.</param>
/// <param name="More">Of tiles: there are more of them.</param>
/// <param name="Rows">Of layers: the front one first.</param>
/// <param name="Back">Of a step: the button before the text.</param>
/// <param name="On">Of a step: the button behind it.</param>
/// <param name="Wrong">Of a form: why it was not taken.</param>
/// <param name="First">Of a form: somebody has asked for it, so it gets the keys, and Enter takes all of it. Of a search: Enter takes the first one that was found.</param>
/// <param name="Tag">Of a card: what kind of thing it is.</param>
/// <param name="Open">Of a card: the button at its corner is on.</param>
/// <param name="Blocks">Of a card: what is in it.</param>
/// <param name="Lines">Of an alert.</param>
/// <param name="People">Of people: one row each.</param>
/// <param name="Done">Of something to copy: what to say when it was.</param>
public sealed record EditorBlock(string Key, string Kind, string? Title = null, string? Text = null, string? Detail = null, string? Label = null, string? Action = null, string? Icon = null, JsonElement Value = default,
    IReadOnlyList<MatChoice?>? Options = null, bool Pair = false, bool Small = false, bool Centred = false, bool Main = false, bool Quiet = false, bool Off = false, IReadOnlyList<EditorPart?>? Parts = null,
    IReadOnlyList<EditorColour?>? Colours = null, int Columns = 0, string? Look = null, bool Turns = false, bool More = false, IReadOnlyList<EditorTile?>? Items = null,
    IReadOnlyList<EditorLayer?>? Rows = null, EditorStep? Back = null, EditorStep? On = null, IReadOnlyList<EditorButton?>? Buttons = null, EditorFields? Form = null, string? Wrong = null, bool First = false, string? Picture = null,
    string? Tag = null, bool Open = false, IReadOnlyList<EditorBlock?>? Blocks = null, IReadOnlyList<EditorLine?>? Lines = null,
    IReadOnlyList<EditorPerson?>? People = null, string? Done = null)
{
    /// <summary>Two lists the window draws beside each other; the page never says that.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<EditorBlock>? Pairs { get; init; }
}

/// <summary>Somebody, a team, or something else with a name.</summary>
/// <param name="Initials">On a round ground of the colour, if there is no icon.</param>
/// <param name="Link">Words that can be pressed behind the detail.</param>
/// <param name="LinkTitle">What that does.</param>
/// <param name="Parts">Instead of a detail: some of the words can be pressed.</param>
/// <param name="Note">Below that, as long as it is.</param>
/// <param name="Text">At the end of the row, when there is nothing to choose.</param>
/// <param name="Options">What there is to choose from at the end of the row.</param>
public sealed record EditorPerson(string Key, string? Title = null, string? Detail = null, string? Note = null, string? Initials = null, string? Icon = null, string? Colour = null, string? Link = null, string? LinkTitle = null,
    IReadOnlyList<EditorPart?>? Parts = null, string? Text = null, IReadOnlyList<MatChoice?>? Options = null, string? Value = null, IReadOnlyList<EditorButton?>? Buttons = null);

/// <summary>Something that lies on the page.</summary>
/// <param name="Depth">In so many groups.</param>
/// <param name="Open">Of a group; null for everything else.</param>
/// <param name="Dim">It is not seen: it is hidden, or a group around it.</param>
public sealed record EditorLayer(string Id, string? Title, string? Icon, int Depth, bool? Open, bool Hidden, bool Dim, bool Locked, bool Selected);

public sealed record EditorStep(string? Title, bool Off);

/// <param name="Text">Empty: the icon stands alone.</param>
public sealed record EditorButton(string Key, string? Text = null, string? Title = null, string? Icon = null, bool Main = false, bool Danger = false, bool Off = false);

/// <param name="Action">The words of a button at its end.</param>
public sealed record EditorLine(string? Text, string? Action);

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
/// <param name="Links">Below the picture, instead of <paramref name="Detail"/>.</param>
/// <param name="Chosen">It stands there now.</param>
public sealed record EditorTile(string Key, string? Title = null, string? Label = null, string? Detail = null, string? Picture = null, bool Mask = false, string? Icon = null, bool Dark = false, double Ratio = 0, double Height = 0,
    bool Off = false, bool Busy = false, IReadOnlyList<EditorVariant?>? Variants = null, int Current = 0, IReadOnlyList<EditorTileLink?>? Links = null, bool Chosen = false);

/// <summary>Words below a tile that lead somewhere: who took the photo.</summary>
public sealed record EditorTileLink(string Key, string? Text);

/// <param name="Colours">Of its dot: one, or a few beside each other; none for a dot that is only on or off.</param>
public sealed record EditorVariant(string Key, string? Title, string? Picture, bool Dark, IReadOnlyList<string>? Colours);

/// <summary>An order for the column, in the words of docs/HOST.md.</summary>
public sealed record SideOrder(int N, string Do, string? Id = null, string? Key = null, string? Item = null, string? Part = null, string? Form = null, object? Value = null, bool? Moving = null, string? Phase = null, double? X = null, double? Y = null,
    string? To = null, string? Where = null);
