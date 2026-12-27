using System.Globalization;

namespace MatCanDesktop.Core.Infrastructure;

/// <summary>The language of the texts a person reads: German where the system is German, English everywhere else.</summary>
public static class CoreLanguage
{
    public static bool IsGerman { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    /// <summary>The language as a page names it.</summary>
    public static string Name => IsGerman ? "de" : "en";

    /// <summary>How the person writes dates and numbers, as a page names it: "de-DE", "en-GB".</summary>
    public static string Locale => (CultureInfo.DefaultThreadCurrentCulture ?? CultureInfo.CurrentCulture).Name is { Length: > 0 } name ? name : IsGerman ? "de-DE" : "en-US";

    public static string T(string german, string english) => IsGerman ? german : english;
}
