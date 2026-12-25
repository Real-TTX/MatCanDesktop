using System.Text.Encodings.Web;
using System.Text.Json;
using MatCan.Logic;

namespace MatCanDesktop.Core.Storage;

/// <summary>Colours, fonts and logos every design can use: "Marke.json" in the folder, so it is the same on every computer that uses it.</summary>
public sealed class BrandStore(LibraryFolder folder, PictureStore pictures, FontStore fonts)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public event Action? Changed;

    /// <summary>What is no longer there (a deleted font, a deleted logo) is left out.</summary>
    public BrandKit Read()
    {
        BrandKit kit;
        try { kit = File.Exists(folder.BrandFile) ? JsonSerializer.Deserialize<BrandKit>(File.ReadAllBytes(folder.BrandFile), Json) ?? new BrandKit() : new BrandKit(); }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException) { kit = new BrandKit(); }
        return Clean(kit);
    }

    public BrandKit Write(BrandKit kit)
    {
        var clean = Clean(kit);
        folder.Write(folder.BrandFile, JsonSerializer.SerializeToUtf8Bytes(clean, Json));
        Changed?.Invoke();
        return clean;
    }

    private BrandKit Clean(BrandKit kit)
    {
        var families = fonts.All().Select(font => font.Family).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? Family(string? name) => name is not null && families.Contains(name) ? name : null;
        return new BrandKit
        {
            Colors = [.. (kit.Colors ?? []).Select(BrandLogic.NormalizeColor).OfType<string>().Distinct().Take(BrandLogic.MaxColors)],
            Fonts = new BrandFonts { Heading = Family(kit.Fonts?.Heading), Subheading = Family(kit.Fonts?.Subheading), Body = Family(kit.Fonts?.Body) },
            Logos = [.. (kit.Logos ?? []).Where(key => pictures.Find(key) is not null).Distinct().Take(BrandLogic.MaxLogos)]
        };
    }
}
