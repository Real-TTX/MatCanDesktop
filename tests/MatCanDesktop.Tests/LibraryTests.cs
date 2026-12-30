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

    /// <summary>The same design with another colour behind it.</summary>
    private int Paint(long id, string colour, bool isAutosave = false)
    {
        var design = Designs.Read(id)!;
        var document = System.Text.Json.Nodes.JsonNode.Parse(design.DocumentJson)!;
        document["pages"]![0]!["background"] = new System.Text.Json.Nodes.JsonObject { ["color"] = colour };
        return Designs.Save(id, design.Revision, document.ToJsonString(), isAutosave).Revision;
    }

    private string Colour(long id) => JsonDocument.Parse(Designs.Read(id)!.DocumentJson).RootElement.GetProperty("pages")[0].GetProperty("background").ToString();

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
