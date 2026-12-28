namespace MatCanDesktop.Core.Editor;

/// <summary>What the page asks, and the menu that is open in it (docs/HOST.md in MatCan, "Dialogs, questions and menus").</summary>
/// <param name="N">The last order the page has carried out.</param>
/// <param name="Same">Nothing but <paramref name="N"/> has changed.</param>
/// <param name="Dialogs">Each one above the one before.</param>
public sealed record EditorDialogs(int N, bool Same, IReadOnlyList<EditorDialog?>? Dialogs, EditorPointMenu? Menu);

/// <summary>A dialog: a form, or blocks as in the column.</summary>
/// <param name="Head">Blocks that stay when the others scroll.</param>
/// <param name="Status">A line at its foot.</param>
/// <param name="Problem">Why something could not be done.</param>
/// <param name="Drops">Files can be dropped on it and pasted.</param>
/// <param name="Buttons">The first one is the one that is meant.</param>
/// <param name="Narrow">Its blocks are read from top to bottom, not looked through.</param>
public sealed record EditorDialog(string Id, string? Title, string? Icon, EditorFields? Form, IReadOnlyList<EditorBlock?>? Head, IReadOnlyList<EditorBlock?>? Blocks, string? Status, string? Problem, bool Drops,
    IReadOnlyList<EditorDialogButton?>? Buttons, bool Narrow = false);

/// <param name="Look">main, danger or null.</param>
/// <param name="Aside">At the other end.</param>
/// <param name="Copy">The program copies this itself, and the page hears nothing of it.</param>
/// <param name="Done">What to say when it was copied.</param>
public sealed record EditorDialogButton(string Key, string? Text, string? Icon = null, string? Look = null, bool Off = false, bool Aside = false, string? Copy = null, string? Done = null);

/// <summary>A menu at a point of the page.</summary>
public sealed record EditorPointMenu(string Id, double X, double Y, IReadOnlyList<EditorEntry?>? Items);

/// <summary>An order for a dialog or a menu, in the words of docs/HOST.md.</summary>
public sealed record DialogOrder(int N, string Do, string? Id = null, string? Key = null, string? Item = null, string? Part = null, object? Value = null, bool? Moving = null, IReadOnlyList<int>? At = null);

/// <summary>The view of a print as the page describes it (docs/HOST.md in MatCan, "The view of a print"): what stands above the sheets.</summary>
/// <param name="State">loading, rendering, ready or error.</param>
/// <param name="Progress">0 to 1; null when nothing is under way.</param>
/// <param name="Error">Why there is nothing to see.</param>
public sealed record EditorPrint(int N, string? State, string? Title, string? Meta, string? Status, double? Progress, EditorNotes? Warnings, string? Error, IReadOnlyList<EditorPrintButton?>? Buttons);

public sealed record EditorNotes(string? Title, IReadOnlyList<string?>? Lines);

public sealed record EditorPrintButton(string Key, string? Text, string? Icon, bool Main, bool Off);

/// <summary>An order for the view of a print.</summary>
public sealed record PrintOrder(int N, string Do, string? Key = null);
