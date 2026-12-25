using Avalonia.Controls;
using Avalonia.Platform.Storage;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Server;
using MatCanDesktop.Dialogs;
using MatDesktop;

namespace MatCanDesktop.Pages;

internal sealed class SettingsPage : Page
{
    private readonly ContentControl _server = new() { HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly MatSettingRow _folder = new() { Title = T("Ordner für deine Designs", "Folder for your designs") };

    public SettingsPage(MainWindow window) : base(window, T("Einstellungen", "Settings"))
    {
        var settings = window.Core.Settings.Read();
        _folder.Content = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8,
            Children = { Ui.IconButton("folder-open", T("Öffnen", "Open"), OpenFolder), Ui.Button("folder", T("Ändern", "Change"), () => _ = ChangeFolderAsync()) }
        };
        var language = new MatLanguageRow { ShowLine = false };
        language.Show(settings.Language.Length > 0 ? settings.Language : null);
        language.LanguageChanged += (_, value) => window.Core.Settings.Update(item => item with { Language = value ?? "" });
        language.RestartRequested += (_, _) => { if (MatRestart.Start()) Window.Close(); };
        var body = new StackPanel { Spacing = 16, Children = { Section("Designs", isFirst: true), Rows(_folder), Section(T("Verbindungen", "Connections")), _server, Section(T("Programm", "Program")), Ui.Card(language) } };
        if (LauncherLink.IsManaged)
            body.Children.Add(Rows(new MatSettingRow { Title = "Updates", Description = T("MatLauncher hält MatCan aktuell.", "MatLauncher keeps MatCan up to date."), Content = Ui.Button("external", T("Im MatLauncher zeigen", "Show in MatLauncher"), () => LauncherLink.ShowInLauncher()) }));
        else if (Updater.CanUpdate) body.Children.Add(Rows(UpdateRows(window.Updater)));
        Frame.Body = MatPage.FormBody(body);
    }

    public override void Refresh()
    {
        _folder.Description = Library.Folder.Root;
        ShowServer();
    }

    private void ShowServer()
    {
        var row = Window.Core.Server is not { } server
            ? new MatSettingRow { Title = "Server", Description = T("Arbeite auch mit den Designs auf deinem MatCan-Server.", "Work with the designs on your MatCan server too."), Content = Ui.Button("plug", T("Server verbinden", "Connect a server"), () => Window.Show(new ConnectPage(Window)), isPrimary: true) }
            : new MatSettingRow { Title = server.Name, Description = F("Verbunden als {0}", "Connected as {0}", server.Account), Content = Ui.Button("x", T("Trennen", "Disconnect"), () => _ = DisconnectAsync(server.Name)) };
        _server.Content = Rows(row);
        if (Window.Core.Server is { } known) _ = CheckAsync(known, row);
    }

    /// <summary>Says it here too when the server is not there or knows this computer no more.</summary>
    private async Task CheckAsync(ServerConnection server, MatSettingRow row)
    {
        try { await server.ReadPlacesAsync(); }
        catch (ServerLostException)
        {
            row.Description = T("Die Verbindung wurde getrennt.", "The connection has ended.");
            row.Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Children = { Ui.Button("plug", T("Neu verbinden", "Connect again"), () => Window.Show(new ConnectPage(Window)), isPrimary: true), Ui.Button("x", T("Trennen", "Disconnect"), () => _ = DisconnectAsync(server.Name)) } };
        }
        catch (Exception exception) when (exception is ServerAwayException or MatCan.Logic.BizException) { row.Description = exception.Message; }
    }

    private Task DisconnectAsync(string name) => TryAsync(async () =>
    {
        if (!await Dialog.AskAsync(Window, F("{0} trennen?", "Disconnect {0}?", name), T("Die Designs bleiben auf dem Server.", "The designs stay on the server."), T("Trennen", "Disconnect"))) return;
        await Window.Core.DisconnectAsync();
        ShowServer();
    });

    private void OpenFolder() => _ = TryAsync(async () =>
    {
        var library = Library;
        await Task.Run(library.Folder.Prepare);
        Ui.OpenExternal(library.Folder.Root);
    });

    private Task ChangeFolderAsync() => TryAsync(async () =>
    {
        var picked = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("Ordner für deine Designs, auch auf einem NAS", "Folder for your designs, also on a NAS") });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } folder || folder == Library.Folder.Root) return;
        var old = Library.Folder.Root;
        var count = (await Task.Run(Library.Designs.List)).Count;
        if (count > 0 && !await Dialog.AskAsync(Window, T("Ordner wechseln?", "Change the folder?"),
                F("MatCan zeigt dann die Designs aus {0}. Deine {1} bisherigen bleiben in {2}.", "MatCan then shows the designs of {0}. Your {1} so far stay in {2}.", folder, count, old), T("Wechseln", "Change"))) return;
        await Task.Run(() => Window.Core.UseFolder(folder));
        Refresh();
    });

    private MatSettingRow[] UpdateRows(Updater updater)
    {
        var itself = new ToggleSwitch { IsChecked = Window.Core.Settings.Read().UpdatesItself, OnContent = "", OffContent = "" };
        itself.IsCheckedChanged += (_, _) => Window.Core.Settings.Update(item => item with { UpdatesItself = itself.IsChecked == true });
        var state = new MatSettingRow { Title = App.Version };
        void Show(string text)
        {
            state.Description = text;
            state.Content = updater.Found is { } found
                ? Ui.Button("download", F("{0} installieren", "Install {0}", found.Version), () => _ = InstallAsync(), isPrimary: true)
                : Ui.Button("refresh", T("Nach Updates suchen", "Look for updates"), () => _ = CheckAsync());
        }
        Task CheckAsync() => TryAsync(async () => Show(await updater.CheckAsync() ? T("Es gibt eine neue Version.", "There is a new version.") : T("MatCan ist aktuell.", "MatCan is up to date.")));
        Task InstallAsync() => TryAsync(async () =>
        {
            state.Description = T("Wird geladen, danach startet MatCan neu …", "Loading, then MatCan starts again …");
            state.Content = null;
            try
            {
                if (!await updater.LoadAsync()) return;
                updater.Install();
                Window.Close();
            }
            catch
            {
                Show("");
                throw;
            }
        });
        Show(updater.Found is null ? "" : T("Es gibt eine neue Version.", "There is a new version."));
        return [new MatSettingRow { Title = T("Automatisch aktualisieren", "Update automatically"), Description = T("Beim Beenden, nie während der Arbeit.", "When MatCan closes, never while you work."), Content = itself }, state];
    }
}
