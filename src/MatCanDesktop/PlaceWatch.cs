using MatCanDesktop.Controls;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Server;

namespace MatCanDesktop;

/// <summary>How the two places of designs are: the folder of this computer and the server. The title bar and the foot of the menu show it.</summary>
internal sealed class PlaceWatch(MatCanApp core)
{
    private int _counting;

    public PlaceState Here { get; private set; } = new("folder", "Designs", "Mat.Accent", core.Library.Folder.Root);
    public PlaceState Server { get; private set; } = NoServer;
    public event Action? Changed;

    private static PlaceState NoServer => new("server", T("Server verbinden", "Connect a server"), null, T("Arbeite auch mit den Designs auf deinem MatCan-Server.", "Work with the designs on your MatCan server too."));

    /// <summary>The folder may be on a NAS: it is read beside the window.</summary>
    public async void Count()
    {
        var (library, turn) = (core.Library, ++_counting);
        var root = library.Folder.Root;
        // Nobody has chosen one yet, and the one MatCan suggests is made with the first design.
        var isChosen = core.Settings.Read().Folder.Length > 0;
        int? count;
        try { count = await Task.Run(() => library.Folder.IsThere || !isChosen ? library.Designs.List().Count : (int?)null); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { count = null; }
        if (turn != _counting) return;
        Here = count is { } designs
            ? new PlaceState("folder", designs == 0 ? T("Noch keine Designs", "No designs yet") : designs == 1 ? "1 Design" : F("{0} Designs", "{0} designs", designs), "Mat.Success", root)
            : new PlaceState("folder", T("Ordner nicht da", "Folder not there"), "Mat.Warning", F("{0} ist nicht erreichbar.", "{0} cannot be reached.", root));
        Changed?.Invoke();
    }

    /// <summary>Another server, or none any more.</summary>
    public void Watch()
    {
        if (core.Server is { } server) server.ReachChanged += () => Ui.Post(() => { if (server == core.Server) ShowServer(server); });
        ShowServer(core.Server);
    }

    private void ShowServer(ServerConnection? server)
    {
        Server = server is null ? NoServer : server.Reach switch
        {
            ServerReach.There => new("server", server.Name, "Mat.Success", F("Verbunden als {0}", "Connected as {0}", server.Account)),
            ServerReach.Away => new("server", server.Name, "Mat.Warning", F("{0} ist gerade nicht erreichbar.", "{0} cannot be reached right now.", server.Name)),
            ServerReach.Locked => new("server", server.Name, "Mat.Warning", T("Der Schlüsselbund ist gesperrt.", "The keyring is locked.")),
            ServerReach.Lost => new("server", server.Name, "Mat.Danger", T("Die Verbindung wurde getrennt.", "The connection has ended.")),
            _ => new("server", server.Name, "Mat.Accent", T("Verbindung wird geprüft …", "Checking the connection …"))
        };
        Changed?.Invoke();
    }
}
