using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Infrastructure;
using MatDesktop;
using Microsoft.Extensions.Logging;

namespace MatCanDesktop;

/// <summary>One MatCan per person. It ends with its window.</summary>
public sealed class App : Application
{
    public const string ProductName = "MatCan", Accent = "#1fb3d6";
    /// <summary>Sent by a setup to the running program.</summary>
    private const string Exit = "--exit";
    private MatCanApp? _core;
    private MainWindow? _window;
    private MatSingleInstance? _instance;

    public App() => Name = ProductName;

    internal Updater? Updater { get; private set; }

    public static string Version { get; } = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>Without the day of the build: the foot of the menu has no room for it, Info has all of it.</summary>
    public static string ShortVersion { get; } = System.Text.RegularExpressions.Regex.Replace(Version, @"-\d{8}$", "");

    public static string Channel { get; } = Metadata("MatCanChannel") ?? "local";

    public static int Build { get; } = int.TryParse(Metadata("MatCanBuildNumber"), out var build) ? build : 0;

    private static string? Metadata(string key) => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(item => item.Key == key)?.Value;

    /// <summary>False while MatCan runs from a folder of the developer: then there is nothing to update.</summary>
    public static bool IsInstalled => OperatingSystem.IsWindows() ? InstallationFor(AppPaths.Find()).IsThis(Environment.ProcessPath) : LinuxApp.Current is not null || Updates.BundleOf(Environment.ProcessPath) is not null;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Installation InstallationFor(AppPaths paths) => new(InstallPlaces.Default, Version, () =>
    {
        using var running = new MatSingleInstance(ProductName, paths.IsSeparate ? paths.DataFolder : null);
        return running.Knock([Exit], TimeSpan.FromSeconds(5));
    });

    /// <summary>The published program is its own setup: started from anywhere else than its folder it installs itself.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool RunSetup(string[] args, AppPaths paths, Action<int> end)
    {
        var installation = InstallationFor(paths);
        var (isUninstall, isQuiet) = (args.Contains(Installation.Uninstall), args.Contains(Installation.Quiet) || args.Contains(Installation.Update));
#if SINGLE_FILE
        var isSetup = isUninstall || isQuiet || !installation.IsThis(Environment.ProcessPath);
#else
        var isSetup = false;
#endif
        if (!isSetup) return false;
        UseLanguage(new JsonFile<Core.Models.AppSettings>(paths.SettingsFile).Read().Language);
        if (!isQuiet)
        {
            Setup.SetupWindow.Show(installation, paths, isUninstall, () => end(0));
            return true;
        }
        try
        {
            if (isUninstall) installation.Remove(null, _ => { });
            else
            {
                installation.Install(Environment.ProcessPath!, new InstallChoices(), _ => { });
                if (args.Contains(Installation.Start)) installation.StartInstalled();
            }
            end(0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException or System.ComponentModel.Win32Exception)
        {
            Directory.CreateDirectory(paths.LogFolder);
            File.AppendAllText(Path.Combine(paths.LogFolder, "setup.log"), $"{DateTime.Now:s} {exception}\n");
            end(1);
        }
        return true;
    }

    public override void Initialize()
    {
        MatTheme.Install(this, new MatThemeOptions(Accent, "#04212b") { Icon = Ui.AppIcon });
        Styles.Add(new StyleInclude(new Uri("avares://MatCanDesktop/")) { Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml") });
        MatAppMenu.Install(this, ProductName, about: () => _window?.ShowInfo(), settings: () => _ = _window?.GoAsync(MainWindow.Place.Settings), quit: () => _window?.Close());
    }

    /// <summary>Before the first text is made.</summary>
    public static void UseLanguage(string setting)
    {
        MatLanguage.Apply(setting.Length > 0 ? setting : null);
        CoreLanguage.IsGerman = MatLanguage.IsGerman;
    }

    /// <param name="theme">As <see cref="MatCanApp.Theme"/>.</param>
    public static void UseTheme(string theme) => MatTheme.SetAppearance(theme switch { "light" => MatAppearance.Light, "dark" => MatAppearance.Dark, _ => MatAppearance.System });

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        var paths = AppPaths.Find();
        var args = desktop.Args ?? [];
        if (OperatingSystem.IsWindows() && RunSetup(args, paths, code => Ui.Post(() => desktop.Shutdown(code)))) return;
        _instance = new MatSingleInstance(ProductName, paths.IsSeparate ? paths.DataFolder : null);
        if (!_instance.TryClaim(args))
        {
            Ui.Post(() => desktop.Shutdown());
            return;
        }
        _instance.SecondStart += (_, second) => Ui.Post(() =>
        {
            if (second.Contains(Exit)) _window?.Close();
            else _window?.BringToFront();
        });

        _core = new MatCanApp(paths, Version);
        UseLanguage(_core.Settings.Read().Language);
        UseTheme(_core.Theme);
        _core.LogFor<App>().LogInformation("MatCan {Version} has started", Version);
        Updater = new Updater(_core);
        // Windows only: "Quit" in the Dock of a Mac asks the same way, and there the script of an update outlives MatCan.
        if (OperatingSystem.IsWindows()) desktop.ShutdownRequested += (_, _) => Updater.IsSessionEnding = true;
        _window = new MainWindow(_core, Updater);
        _window.Closed += (_, _) => _ = EndAsync(desktop);
        _window.Show();
    }

    private async Task EndAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        Updater?.InstallAtEnd();
        Updater?.Dispose();
        if (_core is not null) await _core.DisposeAsync();
        _instance?.Dispose();
        desktop.Shutdown();
    }
}
