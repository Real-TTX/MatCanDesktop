namespace MatCanDesktop.Core.Editor;

/// <summary>Where a link of the editor leads that is no page of the editor.</summary>
public enum EditorExit { Start, Details, Versions, Brand, Left }

/// <summary>What the title bar shows of the open page. The page has no head of its own in this program: it says what it has, and the title bar presses it (<see cref="PageService.Press"/>).</summary>
/// <param name="Design">0 for the view of a print, which has only a name and a way back.</param>
/// <param name="Save">In the word of the editor: saved, dirty, saving, offline, error, conflict, readonly.</param>
/// <param name="File">The menu "Datei"; null is a line between two entries.</param>
/// <param name="Offers">What there is only with a server: series, share, copy.</param>
/// <param name="People">Who else has access to the design, as a sentence; null for nobody.</param>
/// <param name="Editors">How many of them have it open right now.</param>
public sealed record EditorState(long Design, string Name, string Save, bool CanUndo, bool CanRedo, IReadOnlyList<EditorCommand?> File, IReadOnlyList<string> Offers, string? People, int Editors)
{
    public bool IsDesign => Design > 0;
    public bool CanRename => IsDesign && Save != "readonly";
}

/// <param name="Id">What the entry is called when it is pressed; null in the page of an older server, which has only its place in the menu.</param>
/// <param name="Label">In the language of the program; from an older server always German.</param>
/// <param name="Reason">Why it is off, as a sentence.</param>
public sealed record EditorCommand(string? Id, string Label, string? Icon, bool IsDisabled, string? Reason = null);

public sealed record PickedFile(string Name, byte[] Content);

/// <summary>What the editor needs from the program around it. The calls come from the threads of the service.</summary>
public interface IEditorHost
{
    void Leave(EditorExit exit, long? design);
    /// <summary>The page has gone, because what it shows cannot be had any more.</summary>
    void Lose(string message);
    /// <summary>A link for the browser of the system.</summary>
    void Open(Uri address);
    /// <summary>The page could not save and stays open.</summary>
    /// <param name="save">Why, as in <see cref="EditorState.Save"/>: "offline", "error", or "conflict" when the page has asked what to do and the person wants to stay.</param>
    void Stay(string save);
    void Report(EditorState state);
    /// <summary>The row of options is another one now. A page from before the contract says nothing and keeps its own.</summary>
    void Describe(EditorOptions options);
    /// <summary>The column at the left is another one now. A page from before that says nothing and keeps its own.</summary>
    void Describe(EditorSide side);
    /// <summary>The foot is another one now: the pages, the zoom. A page from before that says nothing and keeps its own.</summary>
    void Describe(EditorFoot foot);
    /// <summary>The page asks something else now, or a menu has opened in it. A page from before that says nothing and shows its own.</summary>
    void Describe(EditorDialogs dialogs);
    /// <summary>The view of a print is another one now.</summary>
    void Describe(EditorPrint print);
    /// <summary>A picture the row, the column or the foot has asked for (<see cref="PageService.AskForPicture"/>).</summary>
    /// <param name="scale">So many of its points are one px.</param>
    /// <param name="isMask">Only its shape counts.</param>
    void Picture(string name, byte[] png, double scale, bool isMask);
    /// <summary>The page was pressed while something of the window was open over it.</summary>
    void Touch();
    /// <summary>Asks where a file goes and writes it.</summary>
    Task SaveAsync(string name, byte[] content);
    Task<IReadOnlyList<PickedFile>> PickAsync(string accept, bool isMultiple);
    Task PrintAsync(string name, byte[] pdf);
}
