using System.Text.Json;
using MatCan.Logic;
using MatCanDesktop.Core.Infrastructure;

namespace MatCanDesktop.Core.Storage;

/// <summary>What is known of the pictures of a person, so that a NAS is not read through at every start.</summary>
public sealed record PictureIndex
{
    public IReadOnlyDictionary<string, KnownPicture> Files { get; init; } = new Dictionary<string, KnownPicture>();
}

public sealed record KnownPicture(long Length, long Written, string ContentType, string Extension, int? Width, int? Height, string Hash);

/// <summary>
/// The pictures a design can use: those in "Bilder" and the ones MatCan ships. A design names them by a key, which comes from the name of the file ("Mein Logo.png" is "mein-logo").
/// </summary>
public sealed class PictureStore
{
    private static readonly HashSet<string> Endings = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg" };
    private readonly Lock _gate = new();
    private readonly LibraryFolder folder;
    private readonly WebContent web;
    private readonly JsonFile<PictureIndex> index;
    private readonly Lazy<Dictionary<string, (AssetRow Row, string File)>> _builtIn;
    private readonly Lazy<IReadOnlyList<AssetMotif>> _motifs;
    private (DateTime At, Dictionary<string, (AssetRow Row, string File)> Found) _own = (default, []);

    public PictureStore(LibraryFolder folder, WebContent web, JsonFile<PictureIndex> index)
    {
        (this.folder, this.web, this.index) = (folder, web, index);
        _builtIn = new(() => ReadBuiltIn(web));
        _motifs = new(() => AssetMotifs.Of(BuiltIn.Where(picture => picture.Category == MotifSearch.Category)));
    }

    private sealed record BuiltInPicture(string Key, string Name, string Category, string File, string[]? Tags);

    public IEnumerable<AssetRow> BuiltIn => _builtIn.Value.Values.Select(picture => picture.Row).OrderBy(picture => picture.Id);
    public IEnumerable<AssetRow> Own => Scan().Values.Select(picture => picture.Row);

    /// <summary>The coloured drawings MatCan ships ("Grafiken"), one per motif.</summary>
    public IReadOnlyList<AssetMotif> Motifs => _motifs.Value;

    public AssetRow? Find(string? key) => Locate(key)?.Row;

    /// <summary>The file of a picture; an SVG without what could run or load something.</summary>
    public byte[]? Read(string key)
    {
        if (Locate(key) is not { } found) return null;
        if (found.Row.IsBuiltIn) return web.Read(found.File);
        try
        {
            var bytes = File.ReadAllBytes(found.File);
            return found.Row.Extension == "svg" ? AssetLogic.Prepare(bytes).Bytes : bytes;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BizException) { return null; }
    }

    public AssetUploadResult Add(string fileName, byte[] bytes, string? category)
    {
        AssetLogic.Prepared picture;
        try { picture = AssetLogic.Prepare(bytes); }
        catch (BizException exception) { return new AssetUploadResult(fileName, null, exception.Message, []); }
        lock (_gate)
        {
            // The same picture once more is the one that is there.
            if (Scan(isFresh: true).Values.FirstOrDefault(own => own.Row.ContentHash == picture.Hash).Row is { } same) return new AssetUploadResult(fileName, same, null, picture.Cleaned);
            var name = AssetLogic.IsGenericName(fileName) ? "Bild " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) : LibraryFolder.FileName(Path.GetFileNameWithoutExtension(fileName), "Bild");
            var kind = AssetLogic.UploadCategory(category);
            var place = kind == AssetLogic.UploadsCategory ? folder.Pictures : Path.Combine(folder.Pictures, LibraryFolder.FileName(kind, "Weitere"));
            // Two files that would have the same key ("Logo.png", "logo.svg") get different names, so both keep theirs for good.
            var number = 1;
            string file;
            while (File.Exists(file = Path.Combine(place, (number == 1 ? name : $"{name} ({number})") + "." + picture.Extension)) || Locate(AssetLogic.KeyFromFileName(file)) is not null) number++;
            folder.Write(file, picture.Bytes);
            var row = Scan(isFresh: true).Values.First(own => own.File == file).Row;
            return new AssetUploadResult(fileName, row, null, picture.Cleaned);
        }
    }

    /// <summary>As MatCan's own search: every word somewhere in the name, the key, the tags or the category.</summary>
    public IEnumerable<AssetRow> Search(string? text, string? category, string? group)
    {
        IEnumerable<AssetRow> found = Own.Concat(BuiltIn);
        if (!string.IsNullOrWhiteSpace(category)) found = found.Where(picture => picture.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(group)) found = found.Where(picture => picture.Name.StartsWith(group.Trim() + " · ", StringComparison.OrdinalIgnoreCase));
        foreach (var word in (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            found = found.Where(picture => picture.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || picture.Key.Contains(word, StringComparison.OrdinalIgnoreCase)
                || picture.Tags.Contains(word, StringComparison.CurrentCultureIgnoreCase) || picture.Category.Contains(word, StringComparison.CurrentCultureIgnoreCase));
        return found;
    }

    private (AssetRow Row, string File)? Locate(string? key)
    {
        key = (key ?? "").Trim().ToLowerInvariant();
        if (Scan().TryGetValue(key, out var own)) return own;
        return _builtIn.Value.TryGetValue(key, out var shipped) ? shipped : null;
    }

    private Dictionary<string, (AssetRow Row, string File)> Scan(bool isFresh = false)
    {
        lock (_gate)
        {
            // The editor asks for every picture of a page by itself: one look at the folder serves them all.
            if (!isFresh && DateTime.UtcNow - _own.At < TimeSpan.FromSeconds(3)) return _own.Found;
            var known = index.Read().Files;
            var next = new Dictionary<string, KnownPicture>();
            var found = new Dictionary<string, (AssetRow Row, string File)>(StringComparer.Ordinal);
            var files = Directory.Exists(folder.Pictures)
                ? new DirectoryInfo(folder.Pictures).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                    .Where(file => Endings.Contains(file.Extension)).OrderBy(file => file.FullName, StringComparer.OrdinalIgnoreCase).ToList() : [];
            foreach (var file in files)
            {
                if (!known.TryGetValue(file.FullName, out var picture) || picture.Length != file.Length || picture.Written != file.LastWriteTimeUtc.Ticks)
                {
                    try
                    {
                        var read = AssetLogic.Prepare(File.ReadAllBytes(file.FullName));
                        picture = new KnownPicture(file.Length, file.LastWriteTimeUtc.Ticks, read.ContentType, read.Extension, read.Width, read.Height, read.Hash);
                    }
                    // Still being copied, or no picture: it is looked at again the next time.
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BizException) { continue; }
                }
                next[file.FullName] = picture;
                var name = Path.GetFileNameWithoutExtension(file.Name);
                var parent = Path.GetRelativePath(folder.Pictures, file.DirectoryName!);
                var key = AssetLogic.KeyFromFileName(file.Name);
                // Put there by hand under a name whose key is taken: a key of its own that does not depend on the other files.
                if (found.ContainsKey(key)) key = key[..Math.Min(key.Length, 50)] + "-" + AssetLogic.Sha256Hex(System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(folder.Pictures, file.FullName).Replace('\\', '/').ToLowerInvariant()))[..6];
                found.TryAdd(key, (new AssetRow
                {
                    Key = key, Name = name, Category = parent == "." ? AssetLogic.UploadsCategory : parent.Split(Path.DirectorySeparatorChar)[0], ContentType = picture.ContentType, Extension = picture.Extension,
                    Width = picture.Width, Height = picture.Height, SizeBytes = picture.Length, ContentHash = picture.Hash, SpaceId = 1, CreateDate = file.CreationTimeUtc, UpdateDate = file.LastWriteTimeUtc
                }, file.FullName));
            }
            if (next.Count != known.Count || next.Any(pair => !known.TryGetValue(pair.Key, out var before) || before != pair.Value)) index.Update(_ => new PictureIndex { Files = next });
            _own = (DateTime.UtcNow, found);
            return found;
        }
    }

    private static Dictionary<string, (AssetRow, string)> ReadBuiltIn(WebContent web)
    {
        var list = JsonSerializer.Deserialize<List<BuiltInPicture>>(web.Read("builtin/builtin.json") ?? "[]"u8.ToArray(), JsonSerializerOptions.Web) ?? [];
        var found = new Dictionary<string, (AssetRow, string)>(StringComparer.Ordinal);
        foreach (var picture in list)
        {
            var file = "builtin/" + picture.File;
            if (web.Read(file) is not { } bytes) continue;
            var read = AssetLogic.Prepare(bytes);
            var key = picture.Key.Trim().ToLowerInvariant();
            found.TryAdd(key, (new AssetRow
            {
                Id = found.Count + 1, Key = key, Name = picture.Name, Category = picture.Category, Tags = string.Join(", ", picture.Tags ?? []), ContentType = read.ContentType,
                Extension = read.Extension, Width = read.Width, Height = read.Height, SizeBytes = bytes.Length, ContentHash = read.Hash, IsBuiltIn = true
            }, file));
        }
        return found;
    }
}
