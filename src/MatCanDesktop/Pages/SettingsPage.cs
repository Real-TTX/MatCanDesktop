using Avalonia.Controls;
using Avalonia.Platform.Storage;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Dialogs;
using MatDesktop;

namespace MatCanDesktop.Pages;

internal sealed class SettingsPage : Page
{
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
        var body = new StackPanel { Spacing = 16, Children = { Section("Designs", isFirst: true), Rows(_folder), Section(T("Programm", "Program")), Ui.Card(language) } };
        if (LauncherLink.IsManaged)
            body.Children.Add(Rows(new MatSettingRow { Title = "Updates", Description = T("MatLauncher hält MatCan aktuell.", "MatLauncher keeps MatCan up to date."), Content = Ui.Button("external", T("Im MatLauncher zeigen", "Show in MatLauncher"), () => LauncherLink.ShowInLauncher()) }));
        else if (Updater.CanUpdate) body.Children.Add(Rows(UpdateRows(window.Updater)));
        Frame.Body = MatPage.FormBody(body);
    }

    public override void Refresh() => _folder.Description = Library.Folder.Root;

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
