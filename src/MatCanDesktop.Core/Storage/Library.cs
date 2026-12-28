using MatCan.Core.Documents;
using MatCan.Logic;
using MatCanDesktop.Core.Infrastructure;

namespace MatCanDesktop.Core.Storage;

/// <summary>Everything one folder holds, and what MatCan ships beside it.</summary>
public sealed class Library
{
    public Library(string root, AppPaths paths, WebContent web, TemplateStore templates, TimeProvider time)
    {
        Folder = new LibraryFolder(root);
        Designs = new DesignStore(Folder, new JsonFile<DesignNumbers>(Path.Combine(paths.DataFolder, "designs.json")), time);
        Pictures = new PictureStore(Folder, web, new JsonFile<PictureIndex>(Path.Combine(paths.DataFolder, "pictures.json")));
        Fonts = new FontStore(Folder, web);
        Brand = new BrandStore(Folder, Pictures, Fonts);
        Templates = templates;
    }

    public LibraryFolder Folder { get; }
    public DesignStore Designs { get; }
    public PictureStore Pictures { get; }
    public FontStore Fonts { get; }
    public BrandStore Brand { get; }
    public TemplateStore Templates { get; }

    /// <summary>A new design from a format ("business-card") or a size of one's own.</summary>
    public long Create(string? preset, double? width, double? height, string? unit, string? name = null)
    {
        var format = FormatPresets.Find(preset);
        DesignDocument document;
        if (format is not null) document = FormatPresets.NewDocument(format);
        else
        {
            CheckSize(width, height, unit);
            document = DocumentValidator.Create(width!.Value, height!.Value, unit == "px" ? "px" : "mm");
        }
        return Designs.Create(name ?? (format is null ? "Unbenannt" : "Unbenannt – " + format.TileName), document);
    }

    /// <summary>A new design with a picture on it. The picture is one of the library from now on.</summary>
    public long CreateWith(string fileName, byte[] picture)
    {
        var added = Pictures.Add(fileName, picture, null);
        if (added.Asset is not { } own) throw new BizException(added.Error ?? T("Das Bild lässt sich nicht lesen.", "The picture cannot be read."));
        return Designs.Add(own.Name, DocumentValidator.ToJson(AssetLogic.DocumentWith(own.Key, own.Name, own.Extension, own.Width, own.Height)));
    }

    /// <summary>The same as a file for a server; here nothing is kept.</summary>
    public static byte[] PackWith(string fileName, byte[] picture)
    {
        var (own, key, name) = (AssetLogic.Prepare(picture), AssetLogic.KeyFromFileName(fileName), LibraryFolder.FileName(Path.GetFileNameWithoutExtension(fileName), "Bild"));
        var document = AssetLogic.DocumentWith(key, name, own.Extension, own.Width, own.Height);
        return DesignPackageFormat.Write(new DesignPackage(name, null, null, DocumentValidator.ToJson(document), [new PackageAsset(key, name, AssetLogic.UploadsCategory, own.ContentType, own.Bytes)], []));
    }

    public long UseTemplate(long template)
    {
        var row = Templates.Find(template) ?? throw new NotFoundException();
        var id = Designs.Add(row.Name, Templates.DocumentOf(template)!);
        // It looks like the template until somebody changes it.
        if (Templates.PreviewOf(template) is { } preview) Designs.SaveThumbnail(id, preview);
        return id;
    }

    public (int Revision, DocumentResult Result) Resize(long id, double width, double height, string? unit, bool scale)
    {
        CheckSize(width, height, unit);
        var design = Designs.Read(id) ?? throw new NotFoundException();
        var document = DocumentValidator.Parse(design.DocumentJson) ?? throw new BizException(T("Das Design ist beschädigt.", "The design is damaged."));
        return Designs.Save(id, design.Revision, DocumentValidator.ToJson(DocumentResize.Resize(document, width, height, unit == "px" ? "px" : "mm", scale)), isAutosave: false);
    }

    private static void CheckSize(double? width, double? height, string? unit)
    {
        var kind = unit == "px" ? "px" : "mm";
        var (min, max) = DesignLogic.SizeLimits(kind);
        bool Fits(double? length) => length is { } value && double.IsFinite(value) && value >= min && value <= max;
        if (!Fits(width)) throw new BizException(T($"Die Breite liegt zwischen {min} und {max} {kind}.", $"The width is between {min} and {max} {kind}."));
        if (!Fits(height)) throw new BizException(T($"Die Höhe liegt zwischen {min} und {max} {kind}.", $"The height is between {min} and {max} {kind}."));
    }

    /// <summary>One file with everything in it: the design, its pictures and the fonts MatCan does not ship. Every MatCan reads it.</summary>
    public (string FileName, byte[] Content) Export(long id)
    {
        var design = Designs.Read(id) ?? throw new NotFoundException();
        return (DesignPackageFormat.FileName(design.Name), Pack(design.Name, design.DocumentJson));
    }

    /// <summary>A template as such a file, for a server that begins a design with it.</summary>
    public byte[] ExportTemplate(long template)
    {
        var row = Templates.Find(template) ?? throw new NotFoundException();
        return Pack(row.Name, Templates.DocumentOf(template)!);
    }

    private byte[] Pack(string name, string documentJson)
    {
        var document = DocumentValidator.Parse(documentJson) ?? throw new BizException(T("Das Design ist beschädigt.", "The design is damaged."));
        var pictures = AssetRefs.KeysOf(document).Select(key => Pictures.Find(key)).OfType<AssetRow>()
            .Select(picture => (Row: picture, Bytes: Pictures.Read(picture.Key))).Where(picture => picture.Bytes is not null)
            .Select(picture => new PackageAsset(picture.Row.Key, picture.Row.Name, picture.Row.Category, picture.Row.ContentType, picture.Bytes!)).ToList();
        var fonts = Fonts.OwnOf(Placeholders.FontFamilies(document)).Select(font => new PackageFont(font.Row.Family, font.Row.Weight, font.Row.Style, font.Row.Format, font.Bytes)).ToList();
        return DesignPackageFormat.Write(new DesignPackage(name, null, null, documentJson, pictures, fonts));
    }

    /// <summary>Takes a design file in: one that was exported here or by a MatCan server. Its pictures and fonts go into the folder.</summary>
    public long Import(byte[] file)
    {
        var read = DesignPackageFormat.Read(file);
        if (!read.Ok || read.Package is not { } package) throw new BizException(read.Error ?? T("Das ist keine gültige Design-Datei.", "This is no valid design file."));
        foreach (var font in package.Fonts)
            if (Fonts.Add($"{font.Family}-{font.Weight.Split(' ')[^1]}{(font.Style == "italic" ? "-Italic" : "")}.{font.Format}", font.Bytes).Error is { } problem) throw new BizException($"Die Schrift „{font.Family}“: {problem}");
        var keys = new Dictionary<string, string>();
        foreach (var picture in package.Assets)
        {
            // What MatCan ships is already here.
            if (Pictures.Find(picture.Key) is { IsBuiltIn: true } shipped && shipped.ContentHash == AssetLogic.Sha256Hex(picture.Bytes)) continue;
            var added = Pictures.Add(picture.Key, picture.Bytes, picture.Category);
            if (added.Asset is null) throw new BizException($"Das Bild „{picture.Name}“: {added.Error}");
            if (added.Asset.Key != picture.Key) keys[picture.Key] = added.Asset.Key;
        }
        var document = DocumentValidator.Parse(package.DocumentJson) ?? throw new BizException(T("Das Dokument in der Datei ist ungültig.", "The document in the file is not valid."));
        return Designs.Add(package.Name, DocumentValidator.ToJson(DocumentValidator.Normalize(DesignPackageFormat.RewriteAssetKeys(document, keys))));
    }
}
