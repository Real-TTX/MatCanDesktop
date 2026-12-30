using MatCanDesktop.Core.Infrastructure;

namespace MatCanDesktop.Core.Storage;

/// <summary>
/// The folder a person chose for their designs, on this computer or on a NAS. Everything in it can be read without MatCan:
///   Einladung.dtx.json, Sommerfest/Plakat.dtx.json   the designs, in folders as the person likes
///   Bilder/, Schriften/, Marke.json                  what the designs share
///   .matcan/vorschau, .matcan/verlauf                the preview and the earlier versions of each design, under its name
///   .matcan/papierkorb, .matcan/papierkorb-verlauf   the deleted designs by the moment, and beside them what each had there with a copy to know it by
///   .matcan/verwaist                                 what is left of designs nobody knows
/// </summary>
public sealed class LibraryFolder(string root)
{
    public const string Ending = ".dtx.json";
    internal const string PreviewsName = "vorschau", VersionsName = "verlauf", CopiesName = "design";
    /// <summary>How the names of earlier versions and of the folders in the trash begin, by the clock of the computer: sorted by name they are in the order of time.</summary>
    internal const string Moment = "yyyyMMdd-HHmmss";
    private static readonly char[] Forbidden = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    public string Root { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    public string Pictures => Path.Combine(Root, "Bilder");
    public string Fonts => Path.Combine(Root, "Schriften");
    public string BrandFile => Path.Combine(Root, "Marke.json");
    public string Hidden => Path.Combine(Root, ".matcan");
    public string Thumbnails => Path.Combine(Hidden, PreviewsName);
    public string Versions => Path.Combine(Hidden, VersionsName);
    public string Trash => Path.Combine(Hidden, "papierkorb");
    /// <summary>
    /// The previews and earlier versions of what is in the trash, in folders of the same names as there. Never in the trash itself: older programs at the same NAS take every version in there for a deleted
    /// design, and when they bring one back they delete whatever else is in its folder.
    /// </summary>
    public string TrashedHistory => Path.Combine(Hidden, "papierkorb-verlauf");
    /// <summary>Previews and earlier versions that belong to no design, neither to one that is there nor to one in the trash. Nothing here is ever deleted.</summary>
    public string Strays => Path.Combine(Hidden, "verwaist");

    public bool IsThere => Directory.Exists(Root);

    /// <summary>A folder MatCan suggests before anybody has chosen one.</summary>
    public static string Suggested(AppPaths paths) => paths.IsSeparate ? Path.Combine(paths.DataFolder, "Designs") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MatCan");

    public void Prepare()
    {
        Directory.CreateDirectory(Root);
        if (Directory.Exists(Hidden)) return;
        var hidden = Directory.CreateDirectory(Hidden);
        if (OperatingSystem.IsWindows()) hidden.Attributes |= FileAttributes.Hidden;
    }

    /// <summary>"Sommerfest/Plakat" of a design: its place without the ending, the same on every computer.</summary>
    /// <param name="within">The folder of the trash it is in.</param>
    public string KeyOf(string file, string? within = null) => Path.GetRelativePath(within ?? Root, file)[..^Ending.Length].Replace('\\', '/');

    /// <summary>The folder in the trash of what was deleted at one moment; null for a design that is not deleted.</summary>
    public string? DayOf(string file) => Path.GetRelativePath(Trash, file).Split(Path.DirectorySeparatorChar)[0] is var day && day != ".." ? Path.Combine(Trash, day) : null;

    /// <summary>Where a design in the trash was before it was deleted. One that is not deleted is there.</summary>
    public string HomeOf(string file) => DayOf(file) is { } day ? Path.Combine(Root, Path.GetRelativePath(day, file)) : file;

    public static string[] FoldersIn(string place) => Directory.Exists(place) ? Directory.GetDirectories(place) : [];

    /// <summary>A name as a file may have it, on Windows and on a Mac.</summary>
    public static string FileName(string? name, string fallback)
    {
        var clean = new string([.. (name ?? "").Trim().Select(letter => char.IsControl(letter) || Forbidden.Contains(letter) ? '-' : letter)]);
        if (clean.Length > 120) clean = clean[..120];
        clean = clean.Trim().TrimEnd('.', ' ').TrimStart('.');
        if (clean.Length == 0) return fallback;
        var isReserved = clean.Split('.')[0].ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or ['C', 'O', 'M', >= '0' and <= '9'] or ['L', 'P', 'T', >= '0' and <= '9'];
        return isReserved ? clean + "_" : clean;
    }

    /// <summary>"Plakat", or "Plakat (2)" when there is a file or a folder of that name.</summary>
    public static string Free(string folder, string name, string ending, string? except = null)
    {
        for (var number = 1; ; number++)
        {
            var file = Path.Combine(folder, number == 1 ? name + ending : $"{name} ({number}){ending}");
            if (!Path.Exists(file) || string.Equals(file, except, StringComparison.OrdinalIgnoreCase)) return file;
        }
    }

    /// <summary>Beside the old file first, then in its place: whoever reads meanwhile sees one of the two, and a power cut never leaves half of it.</summary>
    public void Write(string file, ReadOnlySpan<byte> content)
    {
        Prepare();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var next = Path.Combine(Hidden, "neu-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var stream = new FileStream(next, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            Patiently(() => File.Move(next, file, overwrite: true));
        }
        catch
        {
            File.Delete(next);
            throw;
        }
    }

    /// <summary>One writer at a time, also when several computers use the same folder.</summary>
    public IDisposable Lock()
    {
        Prepare();
        FileStream? held = null;
        Patiently(() => held = new FileStream(Path.Combine(Hidden, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        return held!;
    }

    /// <summary>A folder in ".matcan" and those above it, as far as they are empty. The first ones ("verlauf", "papierkorb") stay.</summary>
    public void RemoveEmpty(string place)
    {
        for (; Path.GetDirectoryName(place) is { } above && above != Hidden; place = above)
        {
            if (!Directory.Exists(place)) continue;
            if (Directory.EnumerateFileSystemEntries(place).Any()) return;
            // Never with what is in it: a folder that is not empty after all refuses to go.
            Directory.Delete(place);
        }
    }

    /// <summary>A virus scanner, a sync program or another computer holds a file for a moment.</summary>
    internal static void Patiently(Action work)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { work(); return; }
            catch (Exception exception) when (attempt < 25 && exception is IOException and not DirectoryNotFoundException or UnauthorizedAccessException && attempt < 5) { Thread.Sleep(100); }
        }
    }
}
