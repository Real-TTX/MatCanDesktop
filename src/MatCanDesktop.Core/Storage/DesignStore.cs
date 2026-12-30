using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using MatCan.Core.Documents;
using MatCan.Logic;
using MatCanDesktop.Core.Infrastructure;

namespace MatCanDesktop.Core.Storage;

/// <summary>A design in the list: where it lies says its name, so nothing has to be opened for it.</summary>
public sealed record DesignEntry(long Id, string Name, string Folder, string File, DateTimeOffset Changed, string? Thumbnail);

/// <param name="IsBlank">Made by a click on a format and not touched yet: there is no file of it.</param>
public sealed record DesignContent(long Id, string Name, int Revision, string DocumentJson, bool IsBlank = false);

public sealed record DesignVersion(string File, DateTimeOffset Date, string? Thumbnail);

/// <param name="File">For <see cref="DesignStore.Restore"/>.</param>
public sealed record TrashedDesign(string Name, string File, DateTimeOffset Deleted);

/// <summary>The numbers the editor knows designs by. They belong to this computer; the files know nothing of them.</summary>
public sealed record DesignNumbers
{
    public long Last { get; init; }
    public IReadOnlyDictionary<string, long> Files { get; init; } = new Dictionary<string, long>();
}

/// <summary>The designs as files. The rules for a document are MatCan's own (<see cref="DocumentValidator"/>).</summary>
public sealed class DesignStore(LibraryFolder folder, JsonFile<DesignNumbers> numbers, TimeProvider time)
{
    public const int KeptVersions = 30, KeptTrashDays = 30;
    /// <summary>The same as of a design nobody has changed yet: the editor that renames it goes on with the number it has.</summary>
    private const int FirstRevision = 1;
    /// <summary>Saves by themselves within this time share one earlier version; an explicit one always makes its own.</summary>
    private static readonly TimeSpan VersionWindow = TimeSpan.FromMinutes(10);
    private static readonly JsonWriterOptions Writing = new() { Indented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
    private readonly Lock _gate = new();
    private readonly DesignHistory _history = new(folder, time);
    private readonly Dictionary<long, DesignContent> _blank = [];

    /// <summary>A design was added, changed, renamed or removed.</summary>
    public event Action? Changed;

    /// <summary>All designs of the folder and its folders, the last changed first.</summary>
    public IReadOnlyList<DesignEntry> List()
    {
        var found = Files();
        var ids = IdsOf([.. found.Select(file => file.FullName)]);
        return [.. found.Select((file, at) => Entry(ids[at], file))];
    }

    private List<FileInfo> Files()
    {
        if (!folder.IsThere) return [];
        var own = new[] { folder.Hidden, folder.Pictures, folder.Fonts }.Select(path => path + Path.DirectorySeparatorChar).ToArray();
        return [.. new DirectoryInfo(folder.Root).EnumerateFiles("*" + LibraryFolder.Ending, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System })
            .Where(file => !own.Any(path => file.FullName.StartsWith(path, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(file => file.LastWriteTimeUtc)];
    }

    public DesignEntry? Find(long id) => FileOf(id) is { } file && new FileInfo(file) is { Exists: true } info ? Entry(id, info) : null;

    /// <summary>What it is called now; null when it is gone.</summary>
    public string? NameOf(long id)
    {
        lock (_gate) return _blank.TryGetValue(id, out var blank) ? blank.Name : FileOf(id) is { } file ? NameOf(file) : null;
    }

    private DesignEntry Entry(long id, FileInfo file)
    {
        var parent = Path.GetRelativePath(folder.Root, file.DirectoryName!);
        var thumbnail = ThumbnailOf(file.FullName);
        return new DesignEntry(id, NameOf(file.FullName), parent == "." ? "" : parent.Replace('\\', '/'), file.FullName, file.LastWriteTime, File.Exists(thumbnail) ? thumbnail : null);
    }

    /// <summary>Null when there is no such design (any more).</summary>
    public DesignContent? Read(long id)
    {
        lock (_gate)
        {
            if (_blank.TryGetValue(id, out var blank)) return blank;
            return FileOf(id) is { } file && File.Exists(file) ? ReadFile(id, file) : null;
        }
    }

    /// <summary>A design from a format or a size. Its file comes with the first change.</summary>
    public long Create(string name, DesignDocument document)
    {
        lock (_gate)
        {
            var id = NewId();
            _blank[id] = new DesignContent(id, name, FirstRevision, DocumentValidator.ToJson(document), IsBlank: true);
            return id;
        }
    }

    /// <summary>A design that is a file at once (a copy, a template, an import).</summary>
    public long Add(string name, string documentJson, string? thumbnailFrom = null, string? into = null)
    {
        long id;
        lock (_gate)
        {
            using var held = folder.Lock();
            var file = NewFile(name, into ?? "");
            WriteFile(file, FirstRevision, documentJson);
            if (thumbnailFrom is not null && File.Exists(thumbnailFrom)) folder.Write(ThumbnailOf(file), File.ReadAllBytes(thumbnailFrom));
            id = IdsOf([file])[0];
        }
        Changed?.Invoke();
        return id;
    }

    /// <summary>Saves what the editor holds. <paramref name="revision"/> is the one it began with: when the file is another one by now, somebody else has saved.</summary>
    public (int Revision, DocumentResult Result) Save(long id, int revision, string documentJson, bool isAutosave)
    {
        var result = DocumentValidator.Validate(documentJson);
        if (!result.Ok || result.Json is null) throw new BizException(result.Error ?? T("Das Dokument ist ungültig.", "The document is not valid."));
        int next;
        lock (_gate)
        {
            using var held = folder.Lock();
            if (_blank.TryGetValue(id, out var blank))
            {
                if (blank.Revision != revision) throw new RevisionConflictException(blank.Revision);
                if (blank.DocumentJson == result.Json) return (revision, result);
                MakeFile(blank, result.Json);
                next = FirstRevision;
            }
            else
            {
                if (FileOf(id) is not { } file || !File.Exists(file)) throw new NotFoundException();
                var current = ReadFile(id, file);
                if (current.Revision != revision) throw new RevisionConflictException(current.Revision);
                if (current.DocumentJson == result.Json) return (revision, result);
                KeepVersion(file, isAutosave);
                WriteFile(file, next = current.Revision + 1, result.Json);
            }
        }
        Changed?.Invoke();
        return (next, result);
    }

    /// <returns>The name it has now: signs a file name cannot have are replaced.</returns>
    public string Rename(long id, string? wish)
    {
        if (string.IsNullOrWhiteSpace(wish)) throw new BizException(T("Bitte gib den Namen ein.", "Please enter the name."));
        var name = LibraryFolder.FileName(wish, "Design");
        lock (_gate)
        {
            using var held = folder.Lock();
            // Whoever gives it a name wants to keep it.
            if (_blank.TryGetValue(id, out var blank)) name = NameOf(MakeFile(blank with { Name = name }, blank.DocumentJson));
            else
            {
                if (FileOf(id) is not { } file || !File.Exists(file)) throw new NotFoundException();
                if (name == NameOf(file)) return name;
                var target = Path.Combine(Path.GetDirectoryName(file)!, name + LibraryFolder.Ending);
                if (File.Exists(target) && !string.Equals(target, file, StringComparison.OrdinalIgnoreCase)) throw new BizException(T($"Ein Design mit dem Namen „{name}“ gibt es hier schon.", $"There is already a design named “{name}” here."));
                Move(file, target);
            }
        }
        Changed?.Invoke();
        return name;
    }

    /// <param name="documentJson">What the editor holds; null = as it is saved.</param>
    public long Copy(long id, string? documentJson = null)
    {
        var source = Read(id) ?? throw new NotFoundException();
        if (documentJson is not null)
        {
            var result = DocumentValidator.Validate(documentJson);
            documentJson = result.Ok && result.Json is not null ? result.Json : throw new BizException(result.Error ?? T("Das Dokument ist ungültig.", "The document is not valid."));
        }
        var entry = Find(id);
        return Add(source.Name + " (Kopie)", documentJson ?? source.DocumentJson, entry?.Thumbnail, entry?.Folder);
    }

    /// <summary>Into the trash of the folder, where it stays for a month with all it had.</summary>
    /// <returns>For <see cref="Restore"/>.</returns>
    public string Delete(long id)
    {
        string place;
        lock (_gate)
        {
            using var held = folder.Lock();
            if (FileOf(id) is not { } file || !File.Exists(file)) throw new NotFoundException();
            // Designs deleted together go within the same millisecond: each has a folder of its own.
            var day = LibraryFolder.Free(folder.Trash, time.GetLocalNow().ToString(LibraryFolder.Moment + "-fff", CultureInfo.InvariantCulture), "");
            place = Path.Combine(day, folder.KeyOf(file) + LibraryFolder.Ending);
            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            _history.Move(file, place);
            // The day it went in decides when it leaves, not the day of the last change.
            Directory.SetLastWriteTimeUtc(day, time.GetUtcNow().UtcDateTime);
            // Another design may get the same name: it must not find the drafts of this one.
            numbers.Update(all => all with { Files = all.Files.Where(pair => pair.Key != file).ToDictionary() });
        }
        Changed?.Invoke();
        return place;
    }

    /// <summary>What is in the trash, the last one first.</summary>
    public IReadOnlyList<TrashedDesign> Trashed() => !Directory.Exists(folder.Trash) ? [] :
        [.. Directory.EnumerateDirectories(folder.Trash).SelectMany(day => Directory.EnumerateFiles(day, "*" + LibraryFolder.Ending, SearchOption.AllDirectories).Select(file => new TrashedDesign(NameOf(file), file, Directory.GetLastWriteTime(day))))
            .OrderByDescending(design => design.Deleted)];

    public void Restore(string trashed)
    {
        lock (_gate)
        {
            using var held = folder.Lock();
            var day = folder.DayOf(trashed)!;
            var deleted = Directory.GetLastWriteTimeUtc(day);
            var home = folder.HomeOf(trashed);
            Directory.CreateDirectory(Path.GetDirectoryName(home)!);
            _history.Move(trashed, LibraryFolder.Free(Path.GetDirectoryName(home)!, NameOf(home), LibraryFolder.Ending));
            RemoveEmpty(Path.GetDirectoryName(trashed)!, day, deleted);
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// The folders a design has come back from, as far as they are empty. Older programs put designs deleted at the same moment into one:
    /// the others in it stay, and leave a month after they were deleted.
    /// </summary>
    private void RemoveEmpty(string place, string day, DateTime deleted)
    {
        try
        {
            folder.RemoveEmpty(place);
            // Taking one out has moved the date that says when the others were deleted.
            if (Directory.Exists(day)) Directory.SetLastWriteTimeUtc(day, deleted);
        }
        // The design is back all the same, and EmptyTrash takes what stays.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What has been in the trash for a month leaves for good, with all it had. What lies at the names of designs that are neither here nor there is not touched: somebody may have moved them by hand.</summary>
    public void EmptyTrash()
    {
        var limit = time.GetUtcNow().UtcDateTime.AddDays(-KeptTrashDays);
        var found = GiveBack();
        foreach (var day in LibraryFolder.FoldersIn(folder.Trash).Where(day => Directory.GetLastWriteTimeUtc(day) < limit))
        {
            // What older programs have left of these designs goes with them, unless another one has the name by now. If something is held open, all wait for the next start.
            var isDone = true;
            foreach (var home in Directory.GetFiles(day, "*" + LibraryFolder.Ending, SearchOption.AllDirectories).Select(folder.HomeOf).Where(home => !File.Exists(home)))
                Alone(() => isDone &= _history.HandOver(home));
            if (isDone) Directory.Delete(day, recursive: true);
        }
        foreach (var day in LibraryFolder.FoldersIn(folder.TrashedHistory).Except(found))
            if (DesignHistory.IsOlder(day, limit) && !Directory.Exists(Path.Combine(folder.Trash, Path.GetFileName(day)))) _history.Delete(day);
        if (found.Count > 0) Changed?.Invoke();
    }

    /// <summary>An older program brings only the file of a design back, and so does somebody who takes it out of the trash by hand. The rest follows now.</summary>
    /// <returns>The folders beside the trash where it was.</returns>
    private HashSet<string> GiveBack()
    {
        HashSet<string> found = [];
        var lost = _history.Lost();
        if (lost.Count == 0) return found;
        // It may be in the trash again, with what it has got since still at its name.
        var trashed = Trashed().Select(design => design.File).ToList();
        foreach (var home in trashed.Select(folder.HomeOf).Distinct()) Alone(() => _history.HandOver(home));
        string[] designs = [.. Files().Select(file => file.FullName), .. trashed];
        foreach (var place in lost)
        {
            if (_history.OwnerOf(place, designs) is not { } design) continue;
            Alone(() => _history.GiveBack(place, design));
            found.Add(place.Within);
        }
        return found;
    }

    /// <summary>For what is no single step of a person: nobody else writes meanwhile, neither here nor on another computer.</summary>
    private void Alone(Action work)
    {
        lock (_gate)
        {
            using var held = folder.Lock();
            work();
        }
    }

    // ---------------------------------------------------------------------------------------- previews and earlier versions

    /// <param name="picture">A PNG of the editor or the WebP of a template; what shows it looks at the content.</param>
    public void SaveThumbnail(long id, byte[] picture)
    {
        if (FileOf(id) is not { } file || !File.Exists(file)) return;
        folder.Write(ThumbnailOf(file), picture);
        Changed?.Invoke();
    }

    /// <summary>The earlier versions of a design, the newest first.</summary>
    public IReadOnlyList<DesignVersion> VersionsOf(long id) => FileOf(id) is { } file && VersionFolderOf(file) is var place && Directory.Exists(place)
        ? [.. Directory.EnumerateFiles(place, "*" + LibraryFolder.Ending).OrderDescending(StringComparer.Ordinal).Select(version => new DesignVersion(version, DateOf(version), File.Exists(PictureOf(version)) ? PictureOf(version) : null))] : [];

    /// <summary>The design as it was. What it is now becomes an earlier version itself.</summary>
    public void GoBackTo(long id, DesignVersion version)
    {
        var current = Read(id) ?? throw new NotFoundException();
        // Both are read before anything is saved: the oldest version makes room for that of today.
        var (document, picture) = (ReadFile(id, version.File).DocumentJson, version.Thumbnail is { } thumbnail ? File.ReadAllBytes(thumbnail) : null);
        Save(id, current.Revision, document, isAutosave: false);
        // Nobody draws it anew before the editor opens it.
        if (picture is not null) SaveThumbnail(id, picture);
    }

    private void KeepVersion(string file, bool isAutosave)
    {
        var place = VersionFolderOf(file);
        var now = time.GetLocalNow();
        var kept = Directory.Exists(place) ? Directory.EnumerateFiles(place, "*" + LibraryFolder.Ending).OrderDescending(StringComparer.Ordinal).ToList() : [];
        if (isAutosave && kept.Count > 0 && now - DateOf(kept[0]) < VersionWindow) return;
        Directory.CreateDirectory(place);
        // Two may come within a second (a new size saves twice): the next free one keeps both, in their order, and older programs read the name as well.
        while (File.Exists(NameAt(now))) now = now.AddSeconds(1);
        var version = NameAt(now);
        File.Copy(file, version);
        if (ThumbnailOf(file) is var picture && File.Exists(picture)) File.Copy(picture, PictureOf(version), overwrite: true);
        foreach (var old in kept.Skip(KeptVersions - 1))
        {
            File.Delete(old);
            File.Delete(PictureOf(old));
        }

        string NameAt(DateTimeOffset moment) => Path.Combine(place, moment.ToString(LibraryFolder.Moment, CultureInfo.InvariantCulture) + LibraryFolder.Ending);
    }

    /// <summary>How an earlier version looked: beside it.</summary>
    internal static string PictureOf(string version) => version[..^LibraryFolder.Ending.Length] + ".png";

    private static DateTimeOffset DateOf(string version) => DateTime.TryParseExact(Path.GetFileName(version)[..^LibraryFolder.Ending.Length], LibraryFolder.Moment, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
        ? new DateTimeOffset(date) : File.GetLastWriteTime(version);

    // ---------------------------------------------------------------------------------------- the files

    public static string NameOf(string file) => Path.GetFileName(file)[..^LibraryFolder.Ending.Length];
    private string ThumbnailOf(string file) => _history.Of(file).Preview;
    private string VersionFolderOf(string file) => _history.Of(file).Versions;

    /// <summary>The first file of a design that was only begun.</summary>
    private string MakeFile(DesignContent blank, string documentJson)
    {
        var file = NewFile(blank.Name, "");
        WriteFile(file, FirstRevision, documentJson);
        _blank.Remove(blank.Id);
        numbers.Update(all => all with { Files = new Dictionary<string, long>(all.Files) { [file] = blank.Id } });
        return file;
    }

    private string NewFile(string name, string into)
    {
        var place = Path.Combine(folder.Root, into.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(place);
        var file = LibraryFolder.Free(place, LibraryFolder.FileName(name, "Design"), LibraryFolder.Ending);
        _history.MakeRoom(file);
        return file;
    }

    private void Move(string from, string to)
    {
        _history.Move(from, to);
        numbers.Update(all =>
        {
            var files = new Dictionary<string, long>(all.Files);
            if (files.Remove(from, out var id)) files[to] = id;
            return all with { Files = files };
        });
    }

    /// <summary>The frame of MatCan's own export file (<see cref="DesignPackageFormat"/>), so a server reads it too. The pictures stay in the folder; "Exportieren" puts them in.</summary>
    private void WriteFile(string file, int revision, string documentJson)
    {
        using var content = new MemoryStream();
        using (var writer = new Utf8JsonWriter(content, Writing))
        using (var document = JsonDocument.Parse(documentJson))
        {
            writer.WriteStartObject();
            writer.WriteString("format", DesignPackageFormat.FormatName);
            writer.WriteNumber("version", DesignPackageFormat.Version);
            writer.WriteString("name", NameOf(file));
            writer.WriteNumber("revision", revision);
            writer.WritePropertyName("document");
            document.RootElement.WriteTo(writer);
            writer.WriteEndObject();
        }
        folder.Write(file, content.GetBuffer().AsSpan(0, (int)content.Length));
    }

    private static DesignContent ReadFile(long id, string file)
    {
        var bytes = File.ReadAllBytes(file);
        var read = DesignPackageFormat.Read(bytes);
        if (!read.Ok || read.Package is null) throw new BizException(read.Error ?? T("Das Design ist beschädigt.", "The design is damaged."));
        using var parsed = JsonDocument.Parse(bytes.AsMemory(bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0));
        return new DesignContent(id, NameOf(file), RevisionOf(parsed.RootElement), read.Package.DocumentJson);
    }

    /// <summary>Every save counts on. A design without a number was put into the folder by somebody and is at the beginning.</summary>
    internal static int RevisionOf(JsonElement design) =>
        design.ValueKind == JsonValueKind.Object && design.TryGetProperty("revision", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : FirstRevision;

    private string? FileOf(long id) => numbers.Read().Files.FirstOrDefault(pair => pair.Value == id).Key;

    private long NewId() => numbers.Update(all => all with { Last = all.Last + 1 }).Last;

    private List<long> IdsOf(IReadOnlyList<string> files)
    {
        lock (_gate)
        {
            var known = new Dictionary<string, long>(numbers.Read().Files, StringComparer.OrdinalIgnoreCase);
            if (files.Any(file => !known.ContainsKey(file)))
                numbers.Update(all =>
                {
                    var last = all.Last;
                    foreach (var file in files) if (!known.ContainsKey(file)) known[file] = ++last;
                    return new DesignNumbers { Last = last, Files = new Dictionary<string, long>(known) };
                });
            return [.. files.Select(file => known[file])];
        }
    }
}
