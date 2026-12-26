namespace MatCanDesktop.Core.Models;

/// <summary>What the person has set on this computer.</summary>
public sealed record AppSettings
{
    /// <summary>The folder with the designs, on this computer or a NAS; empty as long as nobody has chosen one.</summary>
    public string Folder { get; init; } = "";
    /// <summary>"de", "en" or empty for the language of the system.</summary>
    public string Language { get; init; } = "";
    /// <summary>"light", "dark" or empty for the one of the system.</summary>
    public string Theme { get; init; } = "";
    public bool UpdatesItself { get; init; } = true;
    public bool IsMenuFolded { get; init; }
    public WindowPlace? Window { get; init; }
    /// <summary>Where the editor answers on this computer. What the browser keeps of an unsaved design belongs to this address, so it stays the same.</summary>
    public int EditorPort { get; init; }
    public ServerSettings? Server { get; init; }
    /// <summary>Where new designs begin; null for this computer.</summary>
    public PlaceChoice? NewIn { get; init; }
}

/// <summary>An area of the server, with the name it had when it was chosen.</summary>
public sealed record PlaceChoice(long Id, string Name);

/// <summary>The MatCan server this computer is connected to. Its key is not in here (<see cref="Infrastructure.TokenStore"/>).</summary>
/// <param name="EditorPort">As <see cref="AppSettings.EditorPort"/>, for the designs of this server.</param>
public sealed record ServerSettings(string Address, string Account, int EditorPort = 0);

/// <summary>Where the window was, in the words of MatDesktop.</summary>
public sealed record WindowPlace(int? X, int? Y, double Width, double Height, string Mode = "Normal");
