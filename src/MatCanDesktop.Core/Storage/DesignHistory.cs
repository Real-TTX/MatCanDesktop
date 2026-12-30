using System.Globalization;
using System.Text.Json;

namespace MatCanDesktop.Core.Storage;

/// <summary>
/// The previews and the earlier versions of the designs. They lie under the name of their design, so they have to go where it goes: to another name, into the trash and back. What lies at a name that no
/// design has is left of an earlier one, and the next design of that name must not have it. Whoever calls holds the lock of the folder.
/// </summary>
internal sealed class DesignHistory(LibraryFolder folder, TimeProvider time)
{
    /// <param name="Within">".matcan" for the designs that are there. What was deleted or put aside at one moment has a folder of its own that looks the same inside.</param>
    public readonly record struct Place(string Within, string Key)
    {
        public string Preview => Path.Combine(Within, LibraryFolder.PreviewsName, Key + ".png");
        public string Versions => Path.Combine(Within, LibraryFolder.VersionsName, Key);
        /// <summary>
        /// Only beside the trash: a copy of the design itself, made when it has got all that is its own. What comes to lie at its name after that is of another one. And when somebody else brings the design
        /// back, it is known again by this.
        /// </summary>
        public string Design => Path.Combine(Within, LibraryFolder.CopiesName, Key + LibraryFolder.Ending);
        public string[] VersionFiles => Directory.Exists(Versions) ? Directory.GetFiles(Versions, "*" + LibraryFolder.Ending) : [];
    }

    /// <param name="file">A design of the folder or one in its trash.</param>
    public Place Of(string file) => folder.DayOf(file) is { } day ? new(Path.Combine(folder.TrashedHistory, Path.GetFileName(day)), folder.KeyOf(file, day)) : new(folder.Hidden, folder.KeyOf(file));

    /// <summary>A design goes from one place to another, and they go with it.</summary>
    public void Move(string from, string to)
    {
        // Those in the trash get what is theirs first: it does not go along with another one, and one that comes back is one of them.
        HandOver(folder.HomeOf(from));
        if (folder.DayOf(to) is null) MakeRoom(to);
        File.Move(from, to);
        Follow(Of(from), to);
    }

    /// <summary>
    /// To be called before a design gets a name. What lies there goes to the designs in the trash that have left it. The rest is put aside and never deleted: somebody may have moved its design by hand, and
    /// that one lives on.
    /// </summary>
    public void MakeRoom(string file)
    {
        // What is held open stays: it is given to its design another time, and nobody would find it again where it is put aside.
        if (HandOver(file) && !File.Exists(file)) Carry(Of(file), new(Aside(), Of(file).Key));
    }

    /// <summary>
    /// Older programs move only the file of a design into the trash. What they leave at its name is given to it, also when another design has the name by now. The preview goes to the last one, as long as
    /// nobody has the name.
    /// </summary>
    /// <returns>Whether nothing that is theirs has stayed.</returns>
    public bool HandOver(string file)
    {
        var isDone = true;
        return Try(() =>
        {
            var (left, last) = (Of(file), "");
            foreach (var day in LibraryFolder.FoldersIn(folder.Trash).Order(StringComparer.Ordinal))
            {
                var trashed = Path.Combine(day, left.Key + LibraryFolder.Ending);
                if (!File.Exists(trashed) || File.Exists(Of(trashed).Design)) continue;
                last = trashed;
                if (Try(() => MoveVersions(left, Of(trashed), OwnOf(trashed, left.VersionFiles.Where(version => IsBefore(version, trashed)))))) Mark(trashed);
                else isDone = false;
            }
            // With versions that are newer than all of these, another design has had the name since, and the preview is its own.
            if (last != "" && !File.Exists(file) && !File.Exists(Of(last).Preview) && left.VersionFiles.All(version => IsBefore(version, last))) isDone &= Try(() => MovePreview(left, Of(last)));
        }) && isDone;
    }

    /// <summary>What lies beside the trash for designs that are not in it any more: an older program or somebody by hand has brought them back or emptied it.</summary>
    public IReadOnlyList<Place> Lost() => [.. LibraryFolder.FoldersIn(folder.TrashedHistory).SelectMany(PlacesIn).Where(place => !File.Exists(Path.Combine(folder.Trash, Path.GetFileName(place.Within), place.Key + LibraryFolder.Ending)))];

    /// <summary>The design it is of, whatever its name is now: it is as it was, or that is its first version by now.</summary>
    public string? OwnerOf(Place lost, IReadOnlyList<string> designs)
    {
        var was = File.ReadAllBytes(lost.Design);
        return designs.FirstOrDefault(design => IsCopy(design, was)) ?? designs.FirstOrDefault(design => Of(design).VersionFiles.Any(version => IsCopy(version, was)));
    }

    public void GiveBack(Place lost, string design)
    {
        if (!File.Exists(design)) return;
        // One that was changed since has been drawn anew. At the name of one that is as it was can only be the preview of another.
        Try(() => { if (File.Exists(Of(design).Preview) && RevisionOf(design) != RevisionOf(lost.Design)) Drop(lost.Preview); });
        Follow(lost, design);
    }

    /// <summary>For good. Only what is surely of the designs that were deleted: what older programs have mixed with it may be of one that lives on, and is put aside.</summary>
    /// <param name="day">A folder beside the trash.</param>
    public void Delete(string day)
    {
        foreach (var place in PlacesIn(day))
            foreach (var file in (string[])[.. OwnOf(place.Design, place.VersionFiles).SelectMany(WithPicture), place.Preview, place.Design])
                if (File.Exists(file)) File.Delete(file);
        if (!Directory.EnumerateFiles(day, "*", SearchOption.AllDirectories).Any()) Directory.Delete(day, recursive: true);
        else
        {
            Directory.CreateDirectory(folder.Strays);
            Directory.Move(day, Aside());
        }
    }

    /// <summary>By the name of the folder: its date changes with what is taken out of it.</summary>
    public static bool IsOlder(string day, DateTime limit)
    {
        var (name, format) = (Path.GetFileName(day), LibraryFolder.Moment);
        return name.Length >= format.Length && DateTime.TryParseExact(name[..format.Length], format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var deleted) && deleted < limit;
    }

    private IEnumerable<Place> PlacesIn(string day)
    {
        var designs = Path.Combine(day, LibraryFolder.CopiesName);
        return Directory.Exists(designs) ? Directory.GetFiles(designs, "*" + LibraryFolder.Ending, SearchOption.AllDirectories).Select(file => new Place(day, folder.KeyOf(file, designs))) : [];
    }

    private string Aside() => LibraryFolder.Free(folder.Strays, time.GetLocalNow().ToString(LibraryFolder.Moment, CultureInfo.InvariantCulture), "");

    /// <summary>What lies at a place goes to where its design is now.</summary>
    private void Follow(Place from, string to)
    {
        if (!Carry(from, Of(to))) return;
        if (folder.DayOf(to) is not null) Mark(to);
        Drop(from.Design);
    }

    private void Mark(string trashed) => Try(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Of(trashed).Design)!);
        File.Copy(trashed, Of(trashed).Design, overwrite: true);
    });

    private void Drop(string file) => Try(() =>
    {
        if (!File.Exists(file)) return;
        File.Delete(file);
        folder.RemoveEmpty(Path.GetDirectoryName(file)!);
    });

    /// <summary>
    /// Which of these versions are of this design. Every save counts on, so going back from the design the revisions fall, and where they do not, one begins that has had the name before. Only a save that has
    /// failed leaves the same one twice.
    /// </summary>
    private static List<string> OwnOf(string design, IEnumerable<string> versions)
    {
        var (own, next, revision) = (new List<string>(), design, RevisionOf(design) ?? int.MaxValue);
        foreach (var version in versions.OrderDescending(StringComparer.Ordinal))
        {
            // One that is damaged goes with those around it.
            var earlier = RevisionOf(version) ?? revision - 1;
            if (earlier > revision || (earlier == revision && !IsCopy(version, File.ReadAllBytes(next)))) break;
            own.Add(next = version);
            revision = earlier;
        }
        return own;
    }

    private static string[] WithPicture(string version) => [version, DesignStore.PictureOf(version)];

    private static bool IsCopy(string file, byte[] of) => new FileInfo(file) is { Exists: true } info && info.Length == of.Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(of);

    /// <summary>Null for a file that is damaged.</summary>
    private static int? RevisionOf(string file)
    {
        try
        {
            using var content = File.OpenRead(file);
            using var design = JsonDocument.Parse(content);
            return DesignStore.RevisionOf(design.RootElement);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Whether a version was made before a design went into the trash: their names begin with the moment.</summary>
    private bool IsBefore(string version, string trashed) => string.CompareOrdinal(Path.GetFileName(version), 0, Path.GetFileName(folder.DayOf(trashed)!), 0, LibraryFolder.Moment.Length) <= 0;

    /// <returns>Whether nothing has stayed behind.</returns>
    private bool Carry(Place from, Place to) => Try(() => MovePreview(from, to)) & Try(() => MoveVersions(from, to));

    private void MovePreview(Place from, Place to)
    {
        if (!File.Exists(from.Preview)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(to.Preview)!);
        File.Move(from.Preview, to.Preview, overwrite: true);
        folder.RemoveEmpty(Path.GetDirectoryName(from.Preview)!);
    }

    /// <param name="only">These with their pictures; null = all.</param>
    private void MoveVersions(Place from, Place to, IEnumerable<string>? only = null)
    {
        var all = Directory.Exists(from.Versions) ? Directory.GetFiles(from.Versions) : [];
        string[] going = only is null ? all : [.. only.SelectMany(WithPicture).Intersect(all)];
        if (going.Length > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to.Versions)!);
            // All at once if nothing else lies there: in the folder of a design "Sommer" are also those of the designs in a folder "Sommer". (The same place is one where only capitals change.)
            var isSame = string.Equals(from.Versions, to.Versions, StringComparison.OrdinalIgnoreCase);
            if (going.Length == all.Length && Directory.GetDirectories(from.Versions).Length == 0 && (isSame || !Directory.Exists(to.Versions))) Directory.Move(from.Versions, to.Versions);
            else
            {
                Directory.CreateDirectory(to.Versions);
                foreach (var file in going) File.Move(file, Path.Combine(to.Versions, Path.GetFileName(file)), overwrite: true);
            }
        }
        folder.RemoveEmpty(from.Versions);
    }

    /// <summary>What somebody holds open or nobody may read stays where it is, and stops no design: without it that one is still whole.</summary>
    private static bool Try(Action work)
    {
        try { LibraryFolder.Patiently(work); return true; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }
}
