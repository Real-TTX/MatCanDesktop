using MatCan.Core.Documents;
using MatCan.Logic;

namespace MatCanDesktop;

/// <summary>The formats and occasions of MatCan in the language of the program. MatCan itself has them in German; the templates and the editor stay German.</summary>
internal static class Names
{
    private static readonly Dictionary<string, string> Formats = new()
    {
        ["a4-portrait"] = "A4 portrait", ["a4-landscape"] = "A4 landscape", ["a5-portrait"] = "Flyer", ["a5-landscape"] = "A5 landscape", ["a6-portrait"] = "Invitation", ["a6-landscape"] = "Card",
        ["din-lang-landscape"] = "DL landscape", ["din-lang-portrait"] = "DL portrait", ["business-card"] = "Business card", ["price-tag"] = "Price tag", ["label-150x100"] = "Label 150 × 100", ["label-100x70"] = "Label",
        ["label-70x50"] = "Label 70 × 50", ["label-58x40"] = "Label 58 × 40", ["name-badge"] = "Name badge", ["bookmark"] = "Bookmark", ["label-round-60"] = "Round label", ["shelf-strip"] = "Shelf label", ["square-100"] = "Square",
        ["card-a6-portrait"] = "Folded card A6 portrait", ["card-a6-landscape"] = "Folded card A6 landscape", ["card-square-145"] = "Folded card, square", ["card-dl-portrait"] = "Folded card DL", ["table-card"] = "Place card",
        ["postcard-a6-landscape"] = "Postcard A6 landscape", ["postcard-a6-portrait"] = "Postcard A6 portrait", ["letterhead-a4"] = "Letterhead", ["certificate-a4"] = "Certificate", ["voucher-dl"] = "Voucher", ["menu-dl"] = "Menu",
        ["table-number"] = "Table number", ["tearoff-a4"] = "Notice with tear-off strips", ["instagram-post"] = "Instagram post", ["instagram-story"] = "Instagram story", ["facebook-cover"] = "Facebook cover", ["presentation"] = "Presentation",
        ["poster-a3-portrait"] = "Poster", ["poster-a2-portrait"] = "Poster A2", ["poster-a3-landscape"] = "Poster A3 landscape"
    };

    private static readonly Dictionary<string, string> Others = new()
    {
        [FormatPresets.Cards] = "Folded cards and postcards", [FormatPresets.Print] = "Stationery and print", [FormatPresets.Paper] = "Paper", [FormatPresets.Labels] = "Labels and cards", [FormatPresets.Screen] = "Screen", [FormatPresets.Posters] = "Posters",
        ["Business"] = "Business", ["Feiertage"] = "Holidays", ["Feste & Events"] = "Parties & events", ["Formulare & Planer"] = "Forms & planners", ["Gastronomie"] = "Restaurants", ["Geburtstag"] = "Birthday",
        ["Handel & Preise"] = "Retail & prices", ["Hochzeit"] = "Wedding", ["Kinder & Familie"] = "Children & family", ["Social Media"] = "Social media", ["Trauer"] = "Condolence", ["Verein & Schule"] = "Clubs & schools"
    };

    public static string Of(FormatPreset format, bool isTile = false) => IsGerman ? isTile ? format.TileName : format.ShortName : Formats.GetValueOrDefault(format.Key, format.ShortName);

    /// <summary>"148 × 210 mm", of a folded card the size it has when it is closed.</summary>
    public static string SizeOf(FormatPreset format) => format.Note.Length > 0 ? T(format.Note, format.Note.Replace("gefaltet", "folded")) : Size(format.Width, format.Height, format.Unit);

    public static string Size(double width, double height, string unit) => string.Create(Culture, $"{width:0.##} × {height:0.##} {unit}");

    /// <summary>A group of formats or an occasion.</summary>
    public static string Of(string german) => IsGerman ? german : Others.GetValueOrDefault(german, german);

    public static string OfOccasion(TemplateFacet occasion) => occasion.Key == TemplateLogic.NoOccasion ? T("Weitere", "Others") : Of(occasion.Name);
}
