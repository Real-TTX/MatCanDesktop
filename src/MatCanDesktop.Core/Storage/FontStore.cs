using System.Text.Json;
using MatCan.Core.Media;
using MatCan.Logic;

namespace MatCanDesktop.Core.Storage;

/// <summary>The fonts MatCan ships and those in "Schriften".</summary>
public sealed class FontStore(LibraryFolder folder, WebContent web)
{
    private readonly Lock _gate = new();
    private readonly Lazy<IReadOnlyList<(FontRow Row, string File)>> _builtIn = new(() => ReadBuiltIn(web));
    /// <summary>By file, its length and its time: a font is read once.</summary>
    private readonly Dictionary<(string, long, DateTime), FontRow?> _known = [];

    private sealed record BuiltInFont(string Family, string File, string Weight, string Style, string? License, string? Source);

    /// <summary>All of them by family. Where a person has a font of their own with the same family, weight and style, theirs wins.</summary>
    public IReadOnlyList<FontRow> All()
    {
        var own = Own();
        var taken = own.Select(font => (font.Row.Family.ToLowerInvariant(), font.Row.Weight, font.Row.Style)).ToHashSet();
        return [.. own.Select(font => font.Row).Concat(_builtIn.Value.Select(font => font.Row).Where(font => !taken.Contains((font.Family.ToLowerInvariant(), font.Weight, font.Style))))
            .OrderBy(font => font.Family, StringComparer.CurrentCultureIgnoreCase).ThenBy(font => font.Style).ThenBy(font => font.Weight)];
    }

    /// <summary>The own fonts of these families, with their files: they travel with an exported design.</summary>
    public IReadOnlyList<(FontRow Row, byte[] Bytes)> OwnOf(IEnumerable<string> families)
    {
        var wanted = families.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Own().Where(font => wanted.Contains(font.Row.Family)).Select(font => (font.Row, File.ReadAllBytes(font.File)))];
    }

    public byte[]? Read(string hashPrefix)
    {
        if (hashPrefix.Length < FontLogic.MinHashPrefix) return null;
        bool Fits(FontRow font) => font.ContentHash.StartsWith(hashPrefix, StringComparison.OrdinalIgnoreCase);
        if (_builtIn.Value.FirstOrDefault(font => Fits(font.Row)) is { Row: not null } shipped) return web.Read(shipped.File);
        return Own().FirstOrDefault(font => Fits(font.Row)) is { Row: not null } own ? File.ReadAllBytes(own.File) : null;
    }

    public FontUploadResult Add(string fileName, byte[] bytes)
    {
        if (bytes.LongLength > FontLogic.MaxFontBytes) return new FontUploadResult(fileName, null, T("Die Schrift ist zu groß (höchstens 8 MB).", "The font is too large (8 MB at most)."));
        if (Describe(fileName, bytes) is not { } font) return new FontUploadResult(fileName, null, T("Das ist keine Schriftdatei. Erlaubt sind TTF, OTF, WOFF und WOFF2.", "This is no font file. TTF, OTF, WOFF and WOFF2 are possible."));
        if (All().FirstOrDefault(other => other.ContentHash == font.ContentHash) is { } same) return new FontUploadResult(fileName, same, null);
        lock (_gate)
        {
            var file = LibraryFolder.Free(folder.Fonts, LibraryFolder.FileName(Path.GetFileNameWithoutExtension(fileName), "Schrift"), "." + font.Format);
            folder.Write(file, bytes);
            return new FontUploadResult(fileName, Own().First(own => own.File == file).Row, null);
        }
    }

    private List<(FontRow Row, string File)> Own()
    {
        if (!Directory.Exists(folder.Fonts)) return [];
        lock (_gate)
        {
            var found = new List<(FontRow, string)>();
            foreach (var file in new DirectoryInfo(folder.Fonts).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(file => file.Extension.ToLowerInvariant() is ".ttf" or ".otf" or ".woff" or ".woff2").OrderBy(file => file.FullName))
            {
                var key = (file.FullName, file.Length, file.LastWriteTimeUtc);
                if (!_known.TryGetValue(key, out var font))
                {
                    try { font = file.Length <= FontLogic.MaxFontBytes ? Describe(file.Name, File.ReadAllBytes(file.FullName)) : null; }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { continue; }
                    _known[key] = font = font is null ? null : font with { Id = 1000 + _known.Count };
                }
                if (font is not null) found.Add((font, file.FullName));
            }
            return found;
        }
    }

    private static FontRow? Describe(string fileName, byte[] bytes)
    {
        var sniffed = FileSniffer.Sniff(bytes);
        if (!sniffed.IsFont) return null;
        var info = FontInfo.Read(bytes);
        var guess = FontLogic.GuessFromFileName(fileName);
        var weight = info is { Weight: > 0 } ? info.IsVariable ? "100 900" : info.Weight.ToString(System.Globalization.CultureInfo.InvariantCulture) : guess.Weight;
        return new FontRow
        {
            Family = FontLogic.CssName(info?.Family ?? guess.Family), Weight = FontLogic.IsValidWeight(weight) ? weight : "400", Style = info is null ? guess.Style : info.Italic ? "italic" : "normal",
            Format = sniffed.Extension, SizeBytes = bytes.Length, ContentHash = AssetLogic.Sha256Hex(bytes), SpaceId = 1
        };
    }

    private static List<(FontRow, string)> ReadBuiltIn(WebContent web)
    {
        var found = new List<(FontRow, string)>();
        foreach (var font in JsonSerializer.Deserialize<List<BuiltInFont>>(web.Read("fonts/fonts.json") ?? "[]"u8.ToArray(), JsonSerializerOptions.Web) ?? [])
        {
            if (web.Read("fonts/" + font.File) is not { } bytes) continue;
            found.Add((new FontRow
            {
                Id = found.Count + 1, Family = FontLogic.CssName(font.Family), Weight = FontLogic.IsValidWeight(font.Weight) ? font.Weight : "400", Style = font.Style == "italic" ? "italic" : "normal",
                Format = FileSniffer.Sniff(bytes).Extension, SizeBytes = bytes.Length, ContentHash = AssetLogic.Sha256Hex(bytes), IsBuiltIn = true, License = font.License ?? "OFL-1.1", Source = font.Source
            }, "fonts/" + font.File));
        }
        return found;
    }
}
