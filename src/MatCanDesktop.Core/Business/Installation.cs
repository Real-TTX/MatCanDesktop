using System.Diagnostics;
using System.Runtime.Versioning;
using MatCanDesktop.Core.Infrastructure;
using MatCanDesktop.Core.Platform;
using Microsoft.Win32;

namespace MatCanDesktop.Core.Business;

/// <summary>Where things go. Tests have places of their own.</summary>
public sealed record InstallPlaces(string ProgramFolder, string StartMenu, string Desktop, string UninstallKey)
{
    public static InstallPlaces Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MatCan"),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MatCan");
}

/// <summary>null = as it is, or on for a first installation.</summary>
public sealed record InstallChoices(bool? DesktopShortcut = null);

/// <summary>The Windows installation for one user, without administrator rights: a folder with one file, a shortcut and the entry in "Installed apps".</summary>
[SupportedOSPlatform("windows")]
public sealed class Installation(InstallPlaces places, string version, Func<bool> askToEnd)
{
    public const string Uninstall = "--uninstall", Quiet = "--quiet", Update = "--update", Start = "--start";

    public string ProgramFolder => places.ProgramFolder;
    public string Executable => Path.Combine(places.ProgramFolder, "MatCan.exe");
    private string StartMenuLink => Path.Combine(places.StartMenu, "MatCan.lnk");
    private string DesktopLink => Path.Combine(places.Desktop, "MatCan.lnk");

    public string? InstalledVersion
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(places.UninstallKey);
            return File.Exists(Executable) ? key?.GetValue("DisplayVersion") as string : null;
        }
    }

    public bool IsThis(string? path) => path is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(Executable), StringComparison.OrdinalIgnoreCase);

    public void Install(string source, InstallChoices choices, Action<string> log)
    {
        var isUpdate = InstalledVersion is not null;
        EndRunning(log);
        Directory.CreateDirectory(places.ProgramFolder);
        if (!IsThis(source)) Retry(() => File.Copy(source, Executable, overwrite: true));
        log(T("Programm kopiert", "Program copied"));
        Link(StartMenuLink);
        if (choices.DesktopShortcut ?? (isUpdate ? File.Exists(DesktopLink) : true)) Link(DesktopLink); else File.Delete(DesktopLink);
        log(T("Verknüpfungen angelegt", "Shortcuts created"));
        using var key = Registry.CurrentUser.CreateSubKey(places.UninstallKey);
        foreach (var (name, value) in new Dictionary<string, object>
        {
            ["DisplayName"] = "MatCan", ["DisplayVersion"] = version, ["Publisher"] = "Matthias Schmoldt", ["DisplayIcon"] = Executable + ",0", ["InstallLocation"] = places.ProgramFolder,
            ["UninstallString"] = $"\"{Executable}\" {Uninstall}", ["QuietUninstallString"] = $"\"{Executable}\" {Uninstall} {Quiet}", ["URLInfoAbout"] = "https://github.com/Real-TTX/MatCanDesktop",
            ["NoModify"] = 1, ["NoRepair"] = 1, ["EstimatedSize"] = (int)(new FileInfo(Executable).Length / 1024), ["InstallDate"] = DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)
        }) key.SetValue(name, value);
        log(isUpdate ? T("Update abgeschlossen", "Update finished") : T("Installation abgeschlossen", "Installation finished"));
    }

    /// <summary>The designs always stay. With <paramref name="data"/> the settings of this computer go as well.</summary>
    public void Remove(AppPaths? data, Action<string> log)
    {
        EndRunning(log);
        File.Delete(StartMenuLink);
        File.Delete(DesktopLink);
        log(T("Verknüpfungen entfernt", "Shortcuts removed"));
        if (data is not null)
        {
            Retry(() => Directory.Delete(data.DataFolder, recursive: true));
            log(T("Einstellungen gelöscht", "Settings deleted"));
        }
        Registry.CurrentUser.DeleteSubKeyTree(places.UninstallKey, throwOnMissingSubKey: false);
        // A program cannot delete its own file while it runs.
        if (IsThis(Environment.ProcessPath)) Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{places.ProgramFolder}\"") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
        else if (Directory.Exists(places.ProgramFolder)) Retry(() => Directory.Delete(places.ProgramFolder, recursive: true));
        log(T("Programm entfernt", "Program removed"));
    }

    public void StartInstalled(string arguments = "") => Process.Start(new ProcessStartInfo(Executable, arguments) { UseShellExecute = false, WorkingDirectory = places.ProgramFolder })?.Dispose();

    private void Link(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ShellLink.Write(path, Executable, places.ProgramFolder, T("Gestaltet Etiketten, Karten, Plakate und mehr", "Designs labels, cards, posters and more"), Executable);
    }

    /// <summary>Asks the running MatCan to end and only then ends it by force. What was typed last waits in the browser of the editor.</summary>
    private void EndRunning(Action<string> log)
    {
        var running = Process.GetProcessesByName("MatCan").Where(process => process.Id != Environment.ProcessId && IsThis(FileOf(process))).ToList();
        if (running.Count == 0) return;
        log(T("Laufendes MatCan wird beendet", "Closing the running MatCan"));
        var isAsked = askToEnd();
        foreach (var process in running)
        {
            using (process)
            {
                // One that does not answer may just be ending: an update starts when the window closes.
                if (process.WaitForExit(TimeSpan.FromSeconds(isAsked ? 20 : 5))) continue;
                try { process.Kill(); process.WaitForExit(TimeSpan.FromSeconds(10)); }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
    }

    private static string? FileOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>Virus scanners hold a file for a moment after its program has ended.</summary>
    private static void Retry(Action work)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { work(); return; }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception exception) when (attempt < 10 && exception is IOException or UnauthorizedAccessException && attempt < 10) { Thread.Sleep(500); }
        }
    }
}
