using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatCan.Logic;
using MatCanDesktop.Core.Storage;
using Xunit;

namespace MatCanDesktop.Tests;

/// <summary>The designs as files: nothing typed is lost, nothing deleted is gone at once.</summary>
public sealed class LibraryTests : IAsyncLifetime
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    private readonly TestApp _app = new();

    private Library Library => _app.Core.Library;
    private DesignStore Designs => Library.Designs;
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public void Somebody_reading_the_settings_does_not_keep_them_from_being_written()
    {
        _app.Core.Settings.Update(settings => settings with { Theme = "dark" });
        var reader = new FileStream(_app.Core.Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        // A thread of its own: those of the pool are busy with the other tests.
        var closing = new Thread(() => { Thread.Sleep(120); reader.Dispose(); });
        closing.Start();
        _app.Core.Settings.Update(settings => settings with { Theme = "light" });
        closing.Join();
        Assert.Contains("light", File.ReadAllText(_app.Core.Paths.SettingsFile));
    }

    /// <summary>The same design with another colour behind it.</summary>
    private int Paint(long id, string colour, bool isAutosave = false)
    {
        var design = Designs.Read(id)!;
        return Designs.Save(id, design.Revision, InColour(design.DocumentJson, colour), isAutosave).Revision;
    }

    private static string InColour(string documentJson, string colour)
    {
        var document = System.Text.Json.Nodes.JsonNode.Parse(documentJson)!;
        document["pages"]![0]!["background"] = new System.Text.Json.Nodes.JsonObject { ["color"] = colour };
        return document.ToJsonString();
    }

    private string Colour(long id) => JsonDocument.Parse(Designs.Read(id)!.DocumentJson).RootElement.GetProperty("pages")[0].GetProperty("background").ToString();

    // ---------------------------------------------------------------------------------------- designs with a history

    private string Document => Library.Templates.DocumentOf(TemplateStore.FirstId)!;
    private long Named(string name) => Designs.List().Single(design => design.Name == name).Id;

    /// <summary>A design that has had these colours, one a minute. Its previews are no pictures here, they say the colour.</summary>
    private long Make(string name, params string[] colours)
    {
        var id = Designs.Add(name, InColour(Document, colours[0]));
        foreach (var colour in colours)
        {
            if (colour != colours[0]) Paint(id, colour);
            Designs.SaveThumbnail(id, Encoding.UTF8.GetBytes(colour));
            _app.Time.Ahead += TimeSpan.FromMinutes(1);
        }
        return id;
    }

    /// <summary>What a person sees of it: the colour of its preview, then those of its earlier versions, the newest first.</summary>
    private List<string> Shown(long id)
    {
        var versions = Designs.VersionsOf(id).Where(version => version.Thumbnail is not null).ToList();
        Assert.All(versions, version => Assert.Contains(File.ReadAllText(version.Thumbnail!), File.ReadAllText(version.File)));
        return [.. versions.Select(version => version.Thumbnail).Prepend(Designs.Find(id)!.Thumbnail).OfType<string>().Select(File.ReadAllText)];
    }

    /// <summary>What ".matcan" holds: "verlauf/Plakat/20261230-101500.png". A folder is in the list when it was left empty.</summary>
    private List<string> Hidden()
    {
        var hidden = Library.Folder.Hidden;
        return [.. Directory.GetFileSystemEntries(hidden, "*", SearchOption.AllDirectories).Where(entry => File.Exists(entry) || (Path.GetDirectoryName(entry) != hidden && Directory.GetFileSystemEntries(entry).Length == 0))
            .Select(entry => Path.GetRelativePath(hidden, entry).Replace('\\', '/')).Where(entry => entry != "lock").Order(StringComparer.Ordinal)];
    }

    /// <summary>An older program deletes a design: only the file goes into the trash.</summary>
    private string DeletedBefore(long id)
    {
        var file = Designs.Find(id)!.File;
        var day = Directory.CreateDirectory(Path.Combine(Library.Folder.Trash, _app.Time.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture))).FullName;
        var trashed = Path.Combine(day, Path.GetFileName(file));
        File.Move(file, trashed);
        Directory.SetLastWriteTimeUtc(day, _app.Time.GetUtcNow().UtcDateTime);
        _app.Time.Ahead += TimeSpan.FromMinutes(1);
        return trashed;
    }

    private string DeletedBefore(string name, params string[] colours) => DeletedBefore(MadeBefore(name, colours));

    /// <summary>An older program makes a design: what it gets lies with that of the others who had the name before.</summary>
    private long MadeBefore(string name, params string[] colours)
    {
        var (folder, made) = (Library.Folder, Designs.Find(Make("Zwischenstand", colours))!);
        File.Move(made.File, Path.Combine(folder.Root, name + LibraryFolder.Ending));
        File.Move(made.Thumbnail!, Path.Combine(folder.Thumbnails, name + ".png"), overwrite: true);
        var (from, to) = (Path.Combine(folder.Versions, made.Name), Directory.CreateDirectory(Path.Combine(folder.Versions, name)).FullName);
        foreach (var version in Directory.Exists(from) ? Directory.GetFiles(from) : []) File.Move(version, Path.Combine(to, Path.GetFileName(version)));
        if (Directory.Exists(from)) Directory.Delete(from);
        return Named(name);
    }

    /// <summary>An older program brings a design back: under the first free name, and it deletes the whole folder the design was in.</summary>
    private void RestoredBefore(string trashed, string? name = null)
    {
        File.Move(trashed, LibraryFolder.Free(Library.Folder.Root, name ?? DesignStore.NameOf(trashed), LibraryFolder.Ending));
        Directory.Delete(Path.GetDirectoryName(trashed)!, recursive: true);
    }

    /// <summary>Somebody renames a design in the Explorer: what it had stays at the old name.</summary>
    private void RenamedByHand(long id, string name)
    {
        var file = Designs.Find(id)!.File;
        File.Move(file, Path.Combine(Path.GetDirectoryName(file)!, name + LibraryFolder.Ending));
    }

    [Fact]
    public void A_new_design_becomes_a_file_with_its_first_change()
    {
        var id = Library.Create("business-card", null, null, null, "Meine Karte");
        Assert.Empty(Designs.List());
        Assert.Equal("Meine Karte", Designs.NameOf(id));
        Paint(id, "#ff0000");
        var design = Assert.Single(Designs.List());
        Assert.Equal((id, "Meine Karte", ""), (design.Id, design.Name, design.Folder));
        Assert.True(File.Exists(Path.Combine(Library.Folder.Root, "Meine Karte.dtx.json")));
        Assert.Contains("#ff0000", Colour(id));
    }

    [Fact]
    public void Two_who_save_the_same_design_do_not_overwrite_each_other()
    {
        var id = Library.UseTemplate(TemplateStore.FirstId);
        var first = Designs.Read(id)!;
        var next = Paint(id, "#00ff00");
        Assert.Equal(first.Revision + 1, next);
        var conflict = Assert.Throws<RevisionConflictException>(() => Designs.Save(id, first.Revision, first.DocumentJson.Replace("\"pages\"", "\"pages\""), false));
        Assert.Equal(next, conflict.CurrentRevision);
        Assert.Contains("#00ff00", Colour(id));
    }

    [Fact]
    public void An_earlier_version_comes_back_with_its_picture_and_the_newer_one_stays()
    {
        var id = Library.UseTemplate(TemplateStore.FirstId);
        Assert.Equal(_app.Core.Templates.PreviewOf(TemplateStore.FirstId), File.ReadAllBytes(Designs.Find(id)!.Thumbnail!));
        Paint(id, "#111111");
        Designs.SaveThumbnail(id, [1, 1, 1]);
        _app.Time.Ahead += TimeSpan.FromMinutes(1);
        Paint(id, "#222222");
        Designs.SaveThumbnail(id, [2, 2, 2]);
        // Those by themselves share one earlier version for ten minutes.
        _app.Time.Ahead += TimeSpan.FromMinutes(1);
        Paint(id, "#333333", isAutosave: true);
        Assert.Equal(2, Designs.VersionsOf(id).Count);
        _app.Time.Ahead += TimeSpan.FromMinutes(11);
        Paint(id, "#444444", isAutosave: true);
        var versions = Designs.VersionsOf(id);
        Assert.Equal(3, versions.Count);
        Assert.Equal([1, 1, 1], File.ReadAllBytes(versions[1].Thumbnail!));
        _app.Time.Ahead += TimeSpan.FromMinutes(1);
        Designs.GoBackTo(id, versions[1]);
        Assert.Contains("#111111", Colour(id));
        Assert.Equal([1, 1, 1], File.ReadAllBytes(Designs.Find(id)!.Thumbnail!));
        Assert.Equal(4, Designs.VersionsOf(id).Count);
        for (var more = 0; more < DesignStore.KeptVersions + 3; more++)
        {
            _app.Time.Ahead += TimeSpan.FromMinutes(1);
            Paint(id, $"#0000{more:x2}");
        }
        Assert.Equal(DesignStore.KeptVersions, Designs.VersionsOf(id).Count);
        Assert.Equal(DesignStore.KeptVersions * 2, Directory.GetFiles(Library.Folder.Versions, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>The editor does it by itself: "Größe ändern" saves what is not saved yet, and at once the new size.</summary>
    [Fact]
    public void Two_saves_within_a_second_keep_two_earlier_versions()
    {
        var id = Library.UseTemplate(TemplateStore.FirstId);
        var before = Colour(id);
        _app.Time.Stop();
        Paint(id, "#111111");
        Designs.SaveThumbnail(id, [1, 1, 1]);
        Library.Resize(id, 200, 100, "mm", scale: true);
        var versions = Designs.VersionsOf(id);
        Assert.Equal(2, versions.Count);
        Assert.True(versions[0].Date > versions[1].Date);
        Assert.Contains("#111111", File.ReadAllText(versions[0].File));
        Assert.Equal([1, 1, 1], File.ReadAllBytes(versions[0].Thumbnail!));
        Designs.GoBackTo(id, versions[1]);
        Assert.Equal(before, Colour(id));
        Assert.Equal(3, Designs.VersionsOf(id).Count);
    }

    [Fact]
    public void A_deleted_design_waits_a_month_in_the_trash()
    {
        var id = Library.UseTemplate(TemplateStore.FirstId);
        var name = Designs.NameOf(id)!;
        var place = Designs.Delete(id);
        Assert.Empty(Designs.List());
        Assert.Equal(name, Assert.Single(Designs.Trashed()).Name);
        var other = Library.UseTemplate(TemplateStore.FirstId);
        Assert.Equal(name, Designs.NameOf(other));
        Designs.Restore(place);
        Assert.Equal([name, name + " (2)"], Designs.List().Select(design => design.Name).Order());
        Assert.Empty(Designs.Trashed());
        Designs.Delete(other);
        _app.Time.Ahead = TimeSpan.FromDays(DesignStore.KeptTrashDays - 1);
        Designs.EmptyTrash();
        Assert.Single(Designs.Trashed());
        _app.Time.Ahead = TimeSpan.FromDays(DesignStore.KeptTrashDays + 1);
        Designs.EmptyTrash();
        Assert.Empty(Designs.Trashed());
        Assert.Single(Designs.List());
    }

    /// <summary>Several chosen, "Löschen", "Rückgängig": for a computer that is one moment.</summary>
    [Fact]
    public void Designs_deleted_at_the_same_moment_all_come_back()
    {
        var document = Library.Templates.DocumentOf(TemplateStore.FirstId)!;
        long[] chosen = [Designs.Add("Karte", document), Designs.Add("Plakat", document, into: "Sommer")];
        Designs.Add("Flyer", document);
        _app.Time.Stop();
        var trashed = chosen.Select(Designs.Delete).ToList();
        Assert.Equal(["Karte", "Plakat"], Designs.Trashed().Select(design => design.Name).Order());
        Assert.Equal(["Flyer"], Keys());
        trashed.ForEach(Designs.Restore);
        Assert.Equal(["Flyer", "Karte", "Sommer/Plakat"], Keys());
        Assert.Empty(Directory.GetFileSystemEntries(Library.Folder.Trash));

        // Two of the same name are two as well.
        trashed = [Designs.Delete(Designs.List().Single(design => design.Name == "Karte").Id), Designs.Delete(Designs.Add("Karte", document))];
        trashed.ForEach(Designs.Restore);
        Assert.Equal(["Flyer", "Karte", "Karte (2)", "Sommer/Plakat"], Keys());
    }

    /// <summary>Older programs put what was deleted at the same moment into one folder; people have such folders in their trash.</summary>
    [Fact]
    public void A_design_that_comes_back_leaves_the_others_of_its_folder_in_the_trash()
    {
        var day = Path.Combine(Library.Folder.Trash, "20261224-180000-123");
        foreach (var (name, into) in new[] { ("Karte", ""), ("Flyer", ""), ("Plakat", "Sommer") })
        {
            var file = Designs.Find(Designs.Add(name, Library.Templates.DocumentOf(TemplateStore.FirstId)!, into: into))!.File;
            Directory.CreateDirectory(Path.Combine(day, into));
            File.Move(file, Path.Combine(day, into, Path.GetFileName(file)));
        }
        Directory.SetLastWriteTimeUtc(day, DateTime.UtcNow.AddDays(-10));
        var deleted = Designs.Trashed()[0].Deleted;

        Restore("Plakat");
        Assert.Equal(["Sommer/Plakat"], Keys());
        Assert.Equal([("Flyer", deleted), ("Karte", deleted)], Designs.Trashed().Select(design => (design.Name, design.Deleted)).Order());
        Restore("Karte");
        Assert.Equal(["Karte", "Sommer/Plakat"], Keys());

        // The last one leaves a month after it was deleted, whenever the others came back.
        _app.Time.Ahead = TimeSpan.FromDays(DesignStore.KeptTrashDays - 11);
        Designs.EmptyTrash();
        Assert.Equal("Flyer", Assert.Single(Designs.Trashed()).Name);
        _app.Time.Ahead = TimeSpan.FromDays(DesignStore.KeptTrashDays - 9);
        Designs.EmptyTrash();
        Assert.Empty(Designs.Trashed());

        void Restore(string name) => Designs.Restore(Designs.Trashed().Single(design => design.Name == name).File);
    }

    /// <summary>The next "Plakat" is another design: it has nothing of the one in the trash, and that one comes back whole.</summary>
    [Fact]
    public void A_deleted_design_takes_its_history_along_and_brings_it_back_under_another_name()
    {
        var trashed = Designs.Delete(Make("Plakat", "#110000", "#220000", "#330000", "#440000"));
        // Older programs take every design file in the trash for a deleted design, and bringing one back they delete what else is in its folder.
        Assert.Equal([trashed], Directory.GetFiles(Library.Folder.Trash, "*", SearchOption.AllDirectories));

        var next = Library.Create("business-card", null, null, null, "Plakat");
        Paint(next, "#550000");
        Assert.Equal("Plakat", Designs.NameOf(next));
        Assert.Empty(Designs.VersionsOf(next));
        Assert.Null(Designs.Find(next)!.Thumbnail);
        Paint(next, "#660000");

        Designs.Restore(trashed);
        Assert.Equal(["#440000", "#330000", "#220000", "#110000"], Shown(Named("Plakat (2)")));
        Assert.Single(Designs.VersionsOf(next));
        Assert.All(Hidden(), file => Assert.Matches("^(verlauf|vorschau)/", file));
    }

    [Fact]
    public void A_renamed_design_keeps_its_own_history_and_gets_no_other()
    {
        Designs.Delete(Make("Plakat", "#110000", "#220000"));
        var trashed = DeletedBefore("Flyer", "#330000", "#440000");
        var id = Make("Karte", "#550000", "#660000");
        foreach (var name in new[] { "Plakat", "Flyer" })
        {
            Assert.Equal(name, Designs.Rename(id, name));
            Assert.Equal(["#660000", "#550000"], Shown(id));
        }
        Designs.Restore(trashed);
        Assert.Equal(["#440000", "#330000"], Shown(Named("Flyer (2)")));
        // On most disks that is the place it has already: what lies there is no other's.
        Assert.Equal("flyer", Designs.Rename(id, "flyer"));
        Assert.Equal(["#660000", "#550000"], Shown(id));
    }

    [Fact]
    public void After_a_month_nothing_is_left_of_a_deleted_design()
    {
        var stays = Make("Flyer", "#110000", "#220000");
        var kept = Hidden();
        Designs.Delete(Make("Plakat", "#330000", "#440000"));
        DeletedBefore("Karte", "#550000", "#660000");
        // An older program empties the trash too, and knows nothing of what lies beside it.
        Directory.Delete(Path.GetDirectoryName(Designs.Delete(Make("Brief", "#770000", "#880000")))!, recursive: true);

        var month = _app.Time.Ahead + TimeSpan.FromDays(DesignStore.KeptTrashDays);
        _app.Time.Ahead = month - TimeSpan.FromHours(1);
        Designs.EmptyTrash();
        // Of each a preview, a version with its picture and a copy to know it by, and the two designs that are still in the trash.
        Assert.Equal(kept.Count + 3 * 4 + 2, Hidden().Count);
        _app.Time.Ahead = month + TimeSpan.FromHours(1);
        Designs.EmptyTrash();
        Assert.Equal(kept, Hidden());
        Assert.Equal(["#220000", "#110000"], Shown(stays));

        // As long as a design is in the trash, all it had stays: the date of its folder counts there, and that may be another one than the day in the name.
        var trashed = Designs.Delete(stays);
        Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(trashed)!, _app.Time.GetUtcNow().UtcDateTime.AddDays(10));
        _app.Time.Ahead += TimeSpan.FromDays(DesignStore.KeptTrashDays + 5);
        Designs.EmptyTrash();
        Designs.Restore(trashed);
        Assert.Equal(["#220000", "#110000"], Shown(Named("Flyer")));
    }

    /// <summary>Older programs left the history at the name, and people have such designs in their trash. New ones all begin with the same name, so several may have had it: each finds its own again.</summary>
    [Fact]
    public void Designs_an_older_program_has_deleted_find_their_history_again()
    {
        Designs.Restore(DeletedBefore("Flyer", "#110000", "#220000"));
        Assert.Equal(["#220000", "#110000"], Shown(Named("Flyer")));

        string[] trashed = [DeletedBefore("Karte", "#110000", "#220000"), DeletedBefore("Karte", "#330000", "#440000", "#550000"), DeletedBefore("Karte", "#660000", "#770000")];
        // There is only the preview of the last one: the older program has written it over the others.
        Designs.Restore(trashed[1]);
        Assert.Equal(["#440000", "#330000"], Shown(Named("Karte")));
        Designs.Restore(trashed[0]);
        Assert.Equal(["#110000"], Shown(Named("Karte (2)")));
        Designs.Restore(trashed[2]);
        Assert.Equal(["#770000", "#660000"], Shown(Named("Karte (3)")));

        // A save that has failed has left the same version twice.
        var id = MadeBefore("Brief", "#110000", "#220000", "#330000");
        var version = Designs.VersionsOf(id)[0];
        foreach (var file in new[] { version.File, version.Thumbnail! }) File.Copy(file, file.Replace(Path.GetFileName(file)[..15], version.Date.AddSeconds(1).ToString("yyyyMMdd-HHmmss")));
        Designs.Restore(DeletedBefore(id));
        Assert.Equal(["#330000", "#220000", "#220000", "#110000"], Shown(Named("Brief")));

        // The name is given to a new one before the old one comes back.
        trashed = [DeletedBefore("Plakat", "#110000", "#220000")];
        Assert.Empty(Shown(Designs.Add("Plakat", Document)));
        Designs.Restore(trashed[0]);
        Assert.Equal(["#220000", "#110000"], Shown(Named("Plakat (2)")));
    }

    /// <summary>A design that was renamed brings versions along that are older than the deletion of the one who had the name before. Then an older program deletes it, too.</summary>
    [Fact]
    public void Two_who_had_the_same_name_one_after_the_other_do_not_mix()
    {
        var second = Make("Karte", "#110000", "#220000");
        var trashed = Designs.Delete(Make("Plakat", "#330000", "#660000", "#770000"));
        Designs.Rename(second, "Plakat");
        string[] both = [trashed, DeletedBefore(second)];
        foreach (var file in both) Designs.Restore(file);
        Assert.Equal(["#770000", "#660000", "#330000"], Shown(Named("Plakat")));
        Assert.Equal(["#220000", "#110000"], Shown(Named("Plakat (2)")));

        // The one before had never been changed, and an older program has deleted that, too.
        second = Make("Brief", "#440000", "#550000");
        both = [DeletedBefore(Designs.Add("Flyer", Document)), ""];
        Designs.Rename(second, "Flyer");
        both[1] = DeletedBefore(second);
        foreach (var file in both) Designs.Restore(file);
        Assert.Empty(Shown(Named("Flyer")));
        Assert.Equal(["#550000", "#440000"], Shown(Named("Flyer (2)")));
        Assert.All(Hidden(), file => Assert.Matches("^(verlauf|vorschau)/", file));
    }

    /// <summary>An older program has given the name of a deleted design to the next one, and the versions of both lie at one place. Every save counts on, so they can be told apart. There is only one preview: that of the second.</summary>
    [Fact]
    public void Two_an_older_program_has_mixed_are_told_apart()
    {
        var (first, second) = (DeletedBefore("Karte", "#110000", "#220000", "#330000"), MadeBefore("Karte", "#440000", "#550000"));
        Assert.Equal(["#550000", "#440000", "#220000", "#110000"], Shown(second));
        var trashed = Designs.Delete(second);
        Designs.Restore(first);
        Assert.Equal(["#220000", "#110000"], Shown(Named("Karte")));
        Designs.Restore(trashed);
        Assert.Equal(["#550000", "#440000"], Shown(Named("Karte (2)")));

        // The second one has not been changed yet.
        (first, second) = (DeletedBefore("Plakat", "#110000", "#220000", "#330000"), MadeBefore("Plakat", "#440000"));
        Designs.Rename(second, "Poster");
        Assert.Equal(["#440000"], Shown(second));
        Designs.Restore(first);
        Assert.Equal(["#220000", "#110000"], Shown(Named("Plakat")));

        (first, second) = (DeletedBefore("Flyer", "#110000", "#220000", "#330000"), MadeBefore("Flyer", "#440000", "#550000"));
        Designs.Restore(first);
        Assert.Equal(["#550000", "#440000"], Shown(second));
        Assert.Equal(["#220000", "#110000"], Shown(Named("Flyer (2)")));
        Assert.All(Hidden(), file => Assert.Matches("^(verlauf|vorschau)/", file));

        // Somebody has renamed the second one in the Explorer, and its preview still lies at the name.
        (first, second) = (DeletedBefore("Notiz", "#110000", "#220000"), MadeBefore("Notiz", "#440000", "#550000"));
        RenamedByHand(second, "Zettel");
        Designs.Restore(first);
        Assert.Equal(["#110000"], Shown(Named("Notiz")));
    }

    /// <summary>When the month is over only what is surely of the deleted design leaves with it.</summary>
    [Fact]
    public void Nothing_of_another_design_leaves_with_a_deleted_one()
    {
        // Another one has the name, and an older program has mixed them.
        DeletedBefore("Flyer", "#110000", "#220000");
        var id = MadeBefore("Flyer", "#330000", "#440000");
        // Somebody has renamed the first one in the Explorer. The second one is deleted by an older program or by this one.
        RenamedByHand(Make("Plakat", "#a10000", "#a20000"), "Plakat alt");
        DeletedBefore("Plakat", "#550000", "#660000");
        RenamedByHand(Make("Karte", "#b10000", "#b20000"), "Karte alt");
        Designs.Delete(MadeBefore("Karte", "#770000", "#880000"));
        // Another one has the name by now, and without the copy nobody can say whose this is.
        Designs.Delete(Make("Brief", "#c10000", "#c20000"));
        Designs.Add("Brief", Document);
        File.Delete(Directory.GetFiles(Library.Folder.TrashedHistory, "Brief.dtx.json", SearchOption.AllDirectories).Single());

        _app.Time.Ahead += TimeSpan.FromDays(DesignStore.KeptTrashDays + 1);
        Designs.EmptyTrash();
        Assert.Empty(Designs.Trashed());
        Assert.Equal(["#440000", "#330000", "#110000"], Shown(id));
        Assert.Equal(["#110000", "#330000", "#440000", "#a10000", "#b10000", "#c10000", "#c20000"], Directory.GetFiles(Library.Folder.Hidden, "*.png", SearchOption.AllDirectories).Select(File.ReadAllText).Order());
    }

    /// <summary>Somebody tidies up in the Explorer, and the history stays behind. Its design lives on, so nothing of it is ever deleted.</summary>
    [Fact]
    public void What_is_of_no_deleted_design_is_put_aside_for_good()
    {
        var into = Directory.CreateDirectory(Path.Combine(Library.Folder.Root, "Sommer")).FullName;
        File.Move(Designs.Find(Make("Plakat", "#110000", "#220000"))!.File, Path.Combine(into, "Plakat.dtx.json"));
        var left = Hidden();
        _app.Time.Ahead += TimeSpan.FromDays(400);
        Designs.EmptyTrash();
        Assert.Equal(left, Hidden());
        Assert.Empty(Shown(Designs.Add("Plakat", Document)));
        _app.Time.Ahead += TimeSpan.FromDays(400);
        Designs.EmptyTrash();
        Assert.Equal(left, Hidden().Select(file => file.Split('/', 3) is ["verwaist", _, var rest] ? rest : file));
    }

    /// <summary>Two computers at one NAS, and one has no update yet: it brings back what the other one has deleted, but not the history.</summary>
    [Fact]
    public void A_design_an_older_program_brings_back_gets_its_history_with_the_next_start()
    {
        string[] trashed = [Designs.Delete(Make("Plakat", "#110000", "#220000")), Designs.Delete(Make("Karte", "#330000", "#440000")), Designs.Delete(Make("Notiz", "#880000"))];
        // This one is older than the deletion too, and has the name by now.
        var other = Make("Flyer", "#550000", "#660000");
        File.SetLastWriteTimeUtc(Designs.Find(other)!.File, DateTime.UtcNow.AddDays(-1));
        Designs.Rename(other, "Plakat");
        // The preview of one that has had the name in between still lies there.
        var between = DeletedBefore("Notiz", "#990000");
        foreach (var file in trashed) RestoredBefore(file);
        // It has been changed there before this program starts again.
        Paint(Named("Karte"), "#770000");
        Designs.SaveThumbnail(Named("Karte"), Encoding.UTF8.GetBytes("#770000"));

        Designs.EmptyTrash();
        Assert.Equal(["#220000", "#110000"], Shown(Named("Plakat (2)")));
        Assert.Equal(["#660000", "#550000"], Shown(other));
        Assert.Equal(["#770000", "#330000"], Shown(Named("Karte")));
        Assert.Equal(2, Designs.VersionsOf(Named("Karte")).Count);
        Assert.Equal(["#880000"], Shown(Named("Notiz")));
        Designs.Restore(between);
        Assert.All(Hidden(), file => Assert.Matches("^(verlauf|vorschau)/", file));
    }

    /// <summary>Whoever has brought it back, and whatever has become of it since: it is known again by what it was when it was deleted.</summary>
    [Fact]
    public void A_design_that_came_back_another_way_is_known_again()
    {
        // By hand: its folder in the trash stays.
        File.Move(Designs.Delete(Make("Plakat", "#110000", "#220000")), Path.Combine(Library.Folder.Root, "Von Hand.dtx.json"));
        // An older program has renamed it since.
        RestoredBefore(Designs.Delete(Make("Karte", "#330000", "#440000")), "Umbenannt");
        // Or it has deleted it again, one as it was, the other one changed.
        string[] trashed = [Designs.Delete(Make("Brief", "#550000", "#660000")), Designs.Delete(Make("Notiz", "#770000", "#880000"))];
        foreach (var file in trashed) RestoredBefore(file);
        Paint(Named("Notiz"), "#990000");
        _app.Time.Ahead += TimeSpan.FromDays(20);
        trashed = [DeletedBefore(Named("Brief")), DeletedBefore(Named("Notiz"))];

        // The month is over since the first deletion, but not since the second.
        _app.Time.Ahead += TimeSpan.FromDays(11);
        Designs.EmptyTrash();
        Assert.Equal(["#220000", "#110000"], Shown(Named("Von Hand")));
        Assert.Equal(["#440000", "#330000"], Shown(Named("Umbenannt")));
        foreach (var file in trashed) Designs.Restore(file);
        Assert.Equal(["#660000", "#550000"], Shown(Named("Brief")));
        Assert.Equal("#770000", Shown(Named("Notiz"))[^1]);
        Assert.Equal(2, Designs.VersionsOf(Named("Notiz")).Count);
        Assert.All(Hidden(), file => Assert.Matches("^(verlauf|vorschau)/", file));
    }

    /// <summary>"Sommer" beside "Sommer/Plakat": the history of the one lies in the folder of the other.</summary>
    [Fact]
    public void A_design_leaves_the_history_of_those_in_a_folder_of_its_name_alone()
    {
        var inside = Designs.Add("Plakat", Document, into: "Sommer");
        Paint(inside, "#110000");
        var id = Make("Sommer", "#220000", "#330000");
        Designs.Rename(id, "Winter");
        Assert.Single(Designs.VersionsOf(inside));
        Designs.Rename(id, "Sommer");
        var trashed = Designs.Delete(id);
        Assert.Single(Designs.VersionsOf(inside));
        Designs.Restore(Designs.Delete(inside));
        Assert.Single(Designs.VersionsOf(Named("Plakat")));
        Designs.Restore(trashed);
        Assert.Equal(["#330000", "#220000"], Shown(Named("Sommer")));
        Assert.Single(Designs.VersionsOf(Named("Plakat")));
    }

    /// <summary>A virus scanner or a sync program has a version open, and on Windows nothing of its folder can be moved then. The design goes its way all the same, and finds its history later.</summary>
    [Fact]
    public void A_history_that_is_held_open_stops_no_design()
    {
        var id = Make("Plakat", "#110000", "#220000");
        string trashed;
        using (Hold(id)) trashed = Designs.Delete(id);
        Designs.Restore(trashed);
        id = Named("Plakat");
        Assert.Equal(["#220000", "#110000"], Shown(id));

        // Another one gets the name while it is held.
        long next;
        using (Hold(id))
        {
            trashed = Designs.Delete(id);
            Assert.Equal("Plakat", Designs.NameOf(next = Designs.Add("Plakat", Document)));
        }
        Designs.Restore(trashed);
        Assert.Empty(Shown(next));
        Assert.Equal(["#220000", "#110000"], Shown(Named("Plakat (2)")));

        // An older program has left it at the name.
        id = MadeBefore("Karte", "#330000", "#440000", "#550000");
        using (Hold(id)) Designs.Restore(DeletedBefore(id));
        id = Named("Karte");
        Assert.Equal(["#550000", "#440000", "#330000"], Shown(id));

        // It lies beside the trash and follows with the next start: the first of its versions goes, the second one stays till the start after, also when the month is over.
        RestoredBefore(Designs.Delete(id));
        Paint(id = Named("Karte"), "#660000");
        _app.Time.Ahead += TimeSpan.FromDays(DesignStore.KeptTrashDays + 1);
        using (File.Open(Directory.GetFiles(Library.Folder.TrashedHistory, "2*.dtx.json", SearchOption.AllDirectories).Max()!, FileMode.Open, FileAccess.Read, FileShare.Read)) Designs.EmptyTrash();
        Designs.EmptyTrash();
        Assert.Equal(["#440000", "#330000"], Shown(id)[^2..]);
        Assert.Equal(3, Designs.VersionsOf(id).Count);
        Assert.All(Hidden(), file => Assert.Matches("^(verlauf|vorschau)/", file));

        // The month is over for one an older program has deleted. It leaves with the start after, and nothing of it stays.
        var others = Hidden();
        id = MadeBefore("Brief", "#770000", "#880000");
        using (Hold(id))
        {
            DeletedBefore(id);
            _app.Time.Ahead += TimeSpan.FromDays(DesignStore.KeptTrashDays + 1);
            Designs.EmptyTrash();
        }
        Designs.EmptyTrash();
        Assert.Equal(others, Hidden());

        FileStream Hold(long design) => File.Open(Designs.VersionsOf(design)[0].File, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    /// <summary>The oldest one makes room for that of today at the very moment it comes back.</summary>
    [Fact]
    public void The_oldest_version_comes_back_with_its_picture()
    {
        var id = Make("Plakat", [.. Enumerable.Range(0, DesignStore.KeptVersions + 1).Select(number => $"#0000{number:x2}")]);
        var versions = Designs.VersionsOf(id);
        Assert.Equal(DesignStore.KeptVersions, versions.Count);
        Designs.GoBackTo(id, versions[^1]);
        Assert.Contains("#000000", Colour(id));
        Assert.Equal(["#000000", $"#0000{DesignStore.KeptVersions:x2}"], Shown(id).Take(2));
        Assert.Equal(DesignStore.KeptVersions, Designs.VersionsOf(id).Count);
    }

    /// <summary>The designs of the folder: "Sommer/Plakat".</summary>
    private IEnumerable<string> Keys() => Designs.List().Select(design => Library.Folder.KeyOf(design.File)).Order(StringComparer.Ordinal);

    [Fact]
    public void Names_become_files_on_every_computer_and_the_history_moves_along()
    {
        var id = Library.UseTemplate(TemplateStore.FirstId);
        Paint(id, "#123456");
        Assert.Equal("Fest- 24-12", Designs.Rename(id, " Fest: 24/12 "));
        Assert.Single(Designs.VersionsOf(id));
        Assert.Equal("CON_", LibraryFolder.FileName("CON", "x"));
        Assert.Equal("x", LibraryFolder.FileName("...", "x"));
        var copy = Designs.Copy(id);
        Assert.Equal("Fest- 24-12 (Kopie)", Designs.NameOf(copy));
        Assert.Throws<BizException>(() => Designs.Rename(copy, "Fest- 24-12"));
        Assert.Throws<BizException>(() => Designs.Rename(copy, "  "));
        // Somebody tidies up in the Explorer: folders are folders here as well.
        var into = Directory.CreateDirectory(Path.Combine(Library.Folder.Root, "Sommer")).FullName;
        File.Move(Designs.Find(copy)!.File, Path.Combine(into, "Plakat.dtx.json"));
        Assert.Equal(["", "Sommer"], Designs.List().Select(design => design.Folder).Order());
    }

    [Fact]
    public void An_exported_design_brings_its_own_pictures_and_fonts_along()
    {
        var picture = Library.Pictures.Add("Mein Foto.png", Png, null).Asset!;
        Assert.Equal(picture.Key, Library.Pictures.Add("Noch einmal.png", Png, null).Asset!.Key);
        var id = Library.Create(null, 100, 50, "mm", "Mit Bild");
        var design = Designs.Read(id)!;
        var document = System.Text.Json.Nodes.JsonNode.Parse(design.DocumentJson)!;
        document["pages"]![0]!["elements"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["id"] = "e1", ["type"] = "image", ["x"] = 1, ["y"] = 1, ["w"] = 20, ["h"] = 20, ["source"] = new System.Text.Json.Nodes.JsonObject { ["asset"] = picture.Key } });
        Designs.Save(id, design.Revision, document.ToJsonString(), false);
        var (name, file) = Library.Export(id);
        Assert.EndsWith(".dtx.json", name);
        _app.Core.UseFolder(_app.Folder("Anderer Ordner"));
        Assert.Empty(Library.Pictures.Own);
        var there = Library.Import(file);
        Assert.Equal("Mit Bild", Designs.NameOf(there));
        Assert.Equal(Png, Library.Pictures.Read(Assert.Single(Library.Pictures.Own).Key));
        Assert.Contains(picture.Key, Designs.Read(there)!.DocumentJson);
        Assert.Throws<BizException>(() => Library.Import("kein Design"u8.ToArray()));
    }

    [Fact]
    public void A_picture_becomes_a_design_of_its_own_size()
    {
        var id = Library.CreateWith("Mein Foto.png", Png);
        var design = Designs.Read(id)!;
        var document = MatCan.Core.Documents.DocumentValidator.Parse(design.DocumentJson)!;
        var own = Assert.Single(Library.Pictures.Own);
        var image = Assert.IsType<MatCan.Core.Documents.ImageElement>(Assert.Single(Assert.Single(document.Pages).Elements));
        Assert.Equal(("Mein Foto", "px", own.Key), (design.Name, document.Unit, image.Source!.Asset));
        Assert.Equal((0, 0, document.Width, document.Height), (image.X, image.Y, image.W, image.H));
        Assert.Single(Designs.List());
        // A drawing has no size of its own: it stands in the middle of a square.
        var drawing = MatCan.Core.Documents.DocumentValidator.Parse(Designs.Read(Library.CreateWith("Logo.svg", "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'><rect width='9' height='9'/></svg>"u8.ToArray()))!.DocumentJson)!;
        Assert.Equal((1080, 1080, 162), (drawing.Width, drawing.Height, drawing.Pages[0].Elements[0].X));
        Assert.Throws<BizException>(() => Library.CreateWith("Brief.txt", "kein Bild"u8.ToArray()));
        Assert.Equal(2, Designs.List().Count());

        // For a server it is a file, and any MatCan reads it.
        var there = Library.Import(Library.PackWith("Mein Foto.png", Png));
        Assert.StartsWith("Mein Foto", Designs.NameOf(there));
        Assert.Contains(own.Key, Designs.Read(there)!.DocumentJson);
        Assert.Equal(2, Library.Pictures.Own.Count());
    }

    [Theory]
    [InlineData(0, 50, "mm"), InlineData(50, 1_000_000, "mm"), InlineData(double.NaN, 50, "px")]
    public void A_size_that_cannot_be_is_refused(double width, double height, string unit) => Assert.Throws<BizException>(() => Library.Create(null, width, height, unit));

    [Fact]
    public void The_brand_keeps_only_what_there_is()
    {
        var logo = Library.Pictures.Add("Logo.png", Png, "Logos").Asset!;
        var kit = Library.Brand.Write(new BrandKit { Colors = ["#1FB3D6", "blau", "#1fb3d6", "#fff"], Fonts = new BrandFonts { Heading = Library.Fonts.All()[0].Family, Body = "Gibt es nicht" }, Logos = [logo.Key, "weg"] });
        Assert.Equal(["#1fb3d6", "#ffffff"], kit.Colors);
        Assert.Equal((Library.Fonts.All()[0].Family, (string?)null), (kit.Fonts.Heading, kit.Fonts.Body));
        Assert.Equal([logo.Key], Library.Brand.Read().Logos);
    }

    [Fact]
    public async Task Many_tiles_ask_for_their_pictures_at_once()
    {
        for (var round = 0; round < 20; round++)
        {
            using var templates = new TemplateStore();
            var ids = templates.Families.Select(family => family.Shown.Id).Take(24).ToList();
            using var start = new Barrier(8);
            var pictures = await Task.WhenAll(Enumerable.Range(0, 8).Select(reader => Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                return ids.Where((_, at) => at % 8 == reader).Select(id => (Tag: templates.PreviewTagOf(id), Picture: templates.PreviewOf(id))).ToList();
            }, TaskCreationOptions.LongRunning)));
            Assert.All(pictures.SelectMany(list => list), item => Assert.True(item is { Tag: not null, Picture.Length: > 0 }));
        }
    }

    /// <summary>After an update of the submodule: dotnet build tests/EditorHost, then node tests/e2e/previews.mjs.</summary>
    [Fact]
    public void Every_template_has_a_preview_of_how_it_is_now()
    {
        var folder = Path.Combine(Repository(), "external", "MatCan", "src", "MatCan", "Demo", "templates");
        using var previews = ZipFile.OpenRead(Path.Combine(Repository(), "src", "MatCanDesktop.Core", "Storage", "previews.zip"));
        using var list = previews.GetEntry("drawn.json")!.Open();
        var drawn = JsonSerializer.Deserialize<Dictionary<string, string>>(list)!;
        var now = Directory.GetFiles(folder, "*.json").ToDictionary(file => Path.GetFileNameWithoutExtension(file), file => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(File.ReadAllText(file).ReplaceLineEndings("\n"))))[..16].ToLowerInvariant());
        Assert.Equal(now.Order(Comparer<KeyValuePair<string, string>>.Create((a, b) => string.CompareOrdinal(a.Key, b.Key))), drawn.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        var templates = _app.Core.Templates;
        Assert.Equal(now.Count, templates.Families.Sum(family => family.Variants.Count));
        Assert.All(templates.Families.SelectMany(family => family.Variants), template => Assert.NotEmpty(templates.PreviewOf(template.Id)!));
    }

    private static string Repository()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "global.json"))) folder = folder.Parent!;
        return folder.FullName;
    }
}
