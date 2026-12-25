using System.Runtime.Versioning;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Infrastructure;
using MatDesktop;

namespace MatCanDesktop.Setup;

/// <summary>Install, update and remove in MatDesktop's setup window. The downloaded program is its own setup.</summary>
[SupportedOSPlatform("windows")]
internal static class SetupWindow
{
    public static MatSetupWindow Create(MatSetupMode mode, string folder, string? installed, Func<MatSetupRun, Task> work)
    {
        IReadOnlyList<MatSetupStep> steps = mode switch
        {
            MatSetupMode.Uninstall => [MatSetupStep.Uninstall(T("MatCan wird von diesem Computer entfernt. Deine Designs bleiben.", "MatCan is removed from this computer. Your designs stay."))],
            MatSetupMode.Update => [MatSetupStep.Welcome(T("Ein laufendes MatCan speichert und wird beendet.", "A running MatCan saves and is closed."))],
            _ =>
            [
                MatSetupStep.Welcome(T("Etiketten, Karten, Plakate und mehr gestalten, auch ohne Internet.", "Design labels, cards, posters and more, also without the internet."), Ui.Text(F("Für dein Benutzerkonto, ohne Administratorrechte, nach\n{0}", "For your user account, without administrator rights, to\n{0}", folder), "MatText.Muted")),
                MatSetupStep.WithOptions(null, MatSetupOption.DesktopShortcut(T("Im Startmenü steht MatCan immer.", "MatCan is always in the Start menu.")) with { IsOn = true })
            ]
        };
        return new MatSetupWindow(new MatSetup(App.ProductName, App.Version, App.Channel, mode, steps, work)
        {
            Logo = Ui.Logo, WordMark = Ui.WordMark(), InstalledVersion = installed,
            Finish = mode == MatSetupMode.Uninstall ? MatSetupStep.Finish(T("MatCan wurde entfernt.", "MatCan was removed."), offersStart: false) : MatSetupStep.Finish(T("MatCan ist installiert.", "MatCan is installed.")),
            DeleteDataText = T("Auch die Einstellungen löschen", "Also delete the settings"),
            DeleteDataDescription = T("Deine Designs bleiben in ihrem Ordner.", "Your designs stay in their folder.")
        });
    }

    public static void Show(Installation installation, AppPaths paths, bool isUninstall, Action done)
    {
        var installed = installation.InstalledVersion;
        MatSetupWindow window = null!;
        window = Create(isUninstall ? MatSetupMode.Uninstall : installed is null ? MatSetupMode.Setup : MatSetupMode.Update, installation.ProgramFolder, installed, run => Task.Run(() =>
        {
            void Report(string step) => run.Progress.Report(new MatSetupReport(step, MatSetupStepState.Done));
            if (isUninstall) installation.Remove(run.DeleteData ? paths : null, Report);
            else installation.Install(Environment.ProcessPath!, installed is null ? new InstallChoices(run.Options.GetValueOrDefault("shortcut")) : new InstallChoices(), Report);
        }));
        var isDone = false;
        void End()
        {
            if (isDone) return;
            isDone = true;
            if (window.StartNow) installation.StartInstalled();
            done();
        }
        window.Finished += (_, _) => End();
        window.Closed += (_, _) => End();
        window.Show();
        window.Activate();
    }
}
