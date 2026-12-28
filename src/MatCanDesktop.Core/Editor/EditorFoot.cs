namespace MatCanDesktop.Core.Editor;

/// <summary>What lies below the open design as the page describes it (docs/HOST.md in MatCan, "The foot"): its pages, the zoom, the snapping.</summary>
/// <param name="N">The last order the page has carried out.</param>
/// <param name="Off">The page has a question open: nothing here can be used.</param>
/// <param name="Ratio">Of a page, width by height.</param>
/// <param name="Count">"1 / 3".</param>
/// <param name="Moves">The pages can be put in another order.</param>
/// <param name="Add">Null: this person may not add one.</param>
/// <param name="Folded">The strip of pages is folded away.</param>
/// <param name="Snaps">What is dragged snaps to edges and to other things.</param>
public sealed record EditorFoot(int N, bool Off, double Ratio, string? Current, string? Count, IReadOnlyList<EditorPage?>? Pages, bool Moves, EditorStep? Add, bool Folded, EditorZoom? Zoom, bool Snaps, EditorFootWords? Words, EditorFootMenu? Menu);

/// <param name="Picture">Its name (<see cref="PageService.AskForPicture"/>); another one as soon as the page looks different.</param>
public sealed record EditorPage(string Id, string? Label, string? Title, string? Picture);

/// <param name="Value">In percent; it may lie beyond the ends of the slider.</param>
/// <param name="Fits">As large as there is room, also when the window gets another size.</param>
public sealed record EditorZoom(double Value, double Min, double Max, bool Fits);

/// <summary>What the buttons are called.</summary>
/// <param name="More">The menu of a page.</param>
/// <param name="Choose">The steps of the zoom.</param>
public sealed record EditorFootWords(string? Fold, string? More, string? Smaller, string? Larger, string? Zoom, string? Choose, string? Fit, string? Snap);

/// <summary>The menu that is open.</summary>
/// <param name="Page">Whose; null for that of the zoom.</param>
public sealed record EditorFootMenu(string Id, string? Page, IReadOnlyList<EditorEntry?>? Items);

/// <summary>An order for the foot, in the words of docs/HOST.md.</summary>
public sealed record FootOrder(int N, string Do, string? Id = null, int? To = null, double? Value = null, int? By = null, IReadOnlyList<int>? At = null);
