using MatCanDesktop.Core.Infrastructure;

namespace MatCanDesktop.Core.Storage;

/// <summary>
/// The folder a person chose for their designs, on this computer or on a NAS. Everything in it can be read without MatCan:
///   Einladung.dtx.json, Sommerfest/Plakat.dtx.json   the designs, in folders as the person likes
///   Bilder/, Schriften/, Marke.json                  what the designs share
///   .matcan/                                         previews, earlier versions, the trash
/// </summary>
public sealed class LibraryFolder(string root)
{
    public const string Ending = ".dtx.json";
    private static readonly char[] Forbidden = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    public string Root { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    public string Pictures => Path.Combine(Root, "Bilder");
    public string Fonts => Path.Combine(Root, "Schriften");
    public string BrandFile => Path.Combine(Root, "Marke.json");
    public string Hidden => Path.Combine(Root, ".matcan");
    public string Thumbnails => Path.Combine(Hidden, "vorschau");
    public string Versions => Path.Combine(Hidden, "verlauf");
    public string Trash => Path.Combine(Hidden, "papierkorb");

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
    public string KeyOf(string file) => Path.GetRelativePath(Root, file)[..^Ending.Length].Replace('\\', '/');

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

    /// <summary>A virus scanner, a sync program or another computer holds a file for a moment.</summary>
    private static void Patiently(Action work)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { work(); return; }
            catch (Exception exception) when (attempt < 25 && exception is IOException and not DirectoryNotFoundException or UnauthorizedAccessException && attempt < 5) { Thread.Sleep(100); }
        }
    }
}
