using System.IO.Compression;
using System.Reflection;

namespace MatCanDesktop.Core.Storage;

/// <summary>The web files of MatCan (editor, fonts, pictures), as they are packed into this program.</summary>
public sealed class WebContent : IDisposable
{
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _files;
    private readonly Lock _gate = new();

    public WebContent()
    {
        _archive = new ZipArchive(Resource("wwwroot.zip"), ZipArchiveMode.Read);
        _files = _archive.Entries.Where(entry => entry.Name.Length > 0).ToDictionary(entry => entry.FullName.Replace('\\', '/'), StringComparer.Ordinal);
    }

    public IEnumerable<string> Names => _files.Keys;

    /// <summary>Changes with the content of a file.</summary>
    public string? TagOf(string name) => _files.TryGetValue(name, out var entry) ? $"{entry.Crc32:x8}-{entry.Length:x}" : null;

    public byte[]? Read(string name)
    {
        if (!_files.TryGetValue(name, out var entry)) return null;
        // All entries share one stream.
        lock (_gate)
        {
            using var stream = entry.Open();
            var content = new byte[entry.Length];
            stream.ReadExactly(content);
            return content;
        }
    }

    public static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is not in the program.");

    public static string Text(string name)
    {
        using var reader = new StreamReader(Resource(name));
        return reader.ReadToEnd();
    }

    public void Dispose() => _archive.Dispose();
}
