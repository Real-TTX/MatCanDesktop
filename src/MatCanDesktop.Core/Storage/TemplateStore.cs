using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using MatCan.Core.Documents;
using MatCan.Logic;
using MatCan.Services;

namespace MatCanDesktop.Core.Storage;

/// <summary>The templates MatCan ships. They are in its assembly; the gallery and its search are MatCan's own.</summary>
public sealed class TemplateStore : IDisposable
{
    /// <summary>Above every number a design of this computer will ever have.</summary>
    public const long FirstId = 1_000_000_000;
    private const string Prefix = "MatCan.Demo.templates.";
    private static readonly Assembly Source = typeof(TemplateSeeder).Assembly;
    private readonly Lazy<(IReadOnlyList<DesignRow> Rows, IReadOnlyList<string> Slugs, IReadOnlyList<TemplateFamilyRow> Families)> _all = new(Load);

    private readonly ZipArchive _previews = new(WebContent.Resource("previews.zip"), ZipArchiveMode.Read);
    /// <summary>Read once, by one thread: an archive reads its list at the first question, and many tiles ask at the same moment.</summary>
    private readonly Lazy<Dictionary<string, ZipArchiveEntry>> _entries;

    public TemplateStore() => _entries = new(() => _previews.Entries.ToDictionary(entry => entry.FullName, StringComparer.Ordinal));

    /// <summary>By occasion, as in the gallery of MatCan.</summary>
    public IReadOnlyList<TemplateFamilyRow> Families => _all.Value.Families;

    public static bool IsTemplate(long id) => id >= FirstId;

    public DesignRow? Find(long id) => id - FirstId is >= 0 and var at && at < _all.Value.Rows.Count ? _all.Value.Rows[(int)at] : null;

    public string? SlugOf(long id) => Find(id) is null ? null : _all.Value.Slugs[(int)(id - FirstId)];

    public string? DocumentOf(long id) => SlugOf(id) is { } slug ? ReadDocument(slug) : null;

    /// <summary>All that fit. MatCan itself hands out <see cref="TemplateLogic.MaxPageSize"/> at a time.</summary>
    public TemplateGallery Gallery(TemplateFilter filter)
    {
        var gallery = TemplateLogic.Gallery(Families, filter, 0, TemplateLogic.MaxPageSize);
        var families = gallery.Families.ToList();
        while (families.Count < gallery.Total) families.AddRange(TemplateLogic.Gallery(Families, filter, families.Count, TemplateLogic.MaxPageSize).Families);
        return gallery with { Families = families };
    }

    /// <summary>The previews are drawn when the program is built (tests/e2e/previews.mjs): drawing hundreds of them on the way would take minutes.</summary>
    public byte[]? PreviewOf(long id)
    {
        if (EntryOf(id) is not { } entry) return null;
        lock (_previews)
        {
            using var stream = entry.Open();
            var content = new byte[entry.Length];
            stream.ReadExactly(content);
            return content;
        }
    }

    public string? PreviewTagOf(long id) => EntryOf(id) is { } entry ? $"{entry.Crc32:x8}" : null;

    public void Dispose() => _previews.Dispose();

    private ZipArchiveEntry? EntryOf(long id) => SlugOf(id) is { } slug ? _entries.Value.GetValueOrDefault(slug + ".webp") : null;

    private static string? ReadDocument(string slug)
    {
        using var file = Open(slug);
        return DocumentValidator.Validate(file.RootElement.GetProperty("document").GetRawText()).Json;
    }

    private static JsonDocument Open(string slug)
    {
        using var stream = Source.GetManifestResourceStream(Prefix + slug + ".json")!;
        return JsonDocument.Parse(stream);
    }

    private static (IReadOnlyList<DesignRow>, IReadOnlyList<string>, IReadOnlyList<TemplateFamilyRow>) Load()
    {
        var slugs = Source.GetManifestResourceNames().Where(name => name.StartsWith(Prefix, StringComparison.Ordinal)).Select(name => name[Prefix.Length..^".json".Length]).Order(StringComparer.Ordinal).ToList();
        var rows = slugs.AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount / 2, 1, 4)).Select((slug, at) =>
        {
            using var file = Open(slug);
            var info = TemplateSeeder.ReadInfo(slug, file.RootElement, root => root) ?? throw new InvalidOperationException($"The template {slug} has no name.");
            var document = file.RootElement.GetProperty("document");
            var look = TemplateLooks.Read(document.GetRawText());
            return new DesignRow
            {
                Id = FirstId + at, Name = info.Name, Category = info.Category, Description = info.Description, IsTemplate = true, Revision = 1, Width = document.GetProperty("width").GetDouble(), Height = document.GetProperty("height").GetDouble(),
                Unit = document.TryGetProperty("unit", out var unit) ? unit.GetString() ?? "mm" : "mm", TemplateFamily = info.Family, TemplateFamilyName = info.FamilyName, TemplateVariant = info.Variant, TemplateOccasion = info.Occasion,
                TemplateTags = info.Tags, TemplateFormat = info.Format, TemplateOrder = info.Order, TemplateKey = slug, Colour = look.Colour, Ratio = look.Ratio
            };
        }).ToList();
        return (rows, slugs, TemplateLogic.Group(rows));
    }
}
