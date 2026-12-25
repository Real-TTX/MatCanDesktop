namespace MatCanDesktop.Core.Editor;

/// <summary>Where a link of the editor leads that is no page of the editor.</summary>
public enum EditorExit { Start, Details, Versions, Brand, Left }

/// <param name="IsSaved">False while something is typed that is not in the file yet.</param>
public sealed record EditorState(long Design, bool IsSaved);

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
    void Stay();
    void Report(EditorState state);
    /// <summary>Asks where a file goes and writes it.</summary>
    Task SaveAsync(string name, byte[] content);
    Task<IReadOnlyList<PickedFile>> PickAsync(string accept, bool isMultiple);
    Task PrintAsync(string name, byte[] pdf);
}
