namespace MatCanDesktop.Core.Models;

/// <summary>What the person has set on this computer.</summary>
public sealed record AppSettings
{
    /// <summary>The folder with the designs, on this computer or a NAS; empty as long as nobody has chosen one.</summary>
    public string Folder { get; init; } = "";
    /// <summary>"de", "en" or empty for the language of the system.</summary>
    public string Language { get; init; } = "";
    public bool UpdatesItself { get; init; } = true;
    /// <summary>Where the editor answers on this computer. What the browser keeps of an unsaved design belongs to this address, so it stays the same.</summary>
    public int EditorPort { get; init; }
}
