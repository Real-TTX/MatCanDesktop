using System.Net;
using System.Text.RegularExpressions;
using MatCanDesktop.Core.Storage;

namespace MatCanDesktop.Core.Editor;

/// <summary>
/// The pages of MatCan's editor without its server. They are made from the very files the server uses (the submodule), so there is no second copy that grows old:
/// what Razor would fill in is filled in here, and what needs a server is left out.
/// </summary>
public sealed partial class EditorPages
{
    /// <summary>Comments, sharing, photo catalogues and the assistant live on a server. The editor asks for each of them before it shows anything.</summary>
    private static readonly string[] ServerScripts =
        ["/js/ai.js", "/js/ai-attach.js", "/js/designer.ai.js", "/js/designer.panel-comments.js", "/js/designer.panel-photos.js", "/js/dt-fonts-more.js", "/js/share.js", "/js/designer.share.js"];

    private readonly WebContent _web;
    private readonly string _sprite;
    private readonly string _designer, _run;
    private readonly IReadOnlyList<string> _designerStyles, _designerScripts;

    public EditorPages(WebContent web)
    {
        _web = web;
        // As the server does it: the symbols of the app inside the sprite of the toolkit.
        var toolkit = Text("ui/matui-icons.svg");
        var own = Text("img/dt-icons.svg");
        _sprite = toolkit.Replace("</svg>", own[(own.IndexOf('>') + 1)..own.LastIndexOf("</svg>", StringComparison.Ordinal)] + "</svg>", StringComparison.Ordinal);

        var designer = Comments().Replace(WebContent.Text("Designer.cshtml").ReplaceLineEndings("\n"), "");
        var section = designer.IndexOf("@section Scripts", StringComparison.Ordinal);
        _designer = Fill(OnlyForEditors().Replace(designer[designer.IndexOf("<div class=\"dt-ds", StringComparison.Ordinal)..section], "$1"));
        _designerStyles = [.. StyleNames().Matches(EditorStyles().Match(designer).Groups[1].Value).Select(match => match.Value)];
        _designerScripts = [.. ScriptNames().Matches(OnlyForGuests().Replace(designer[section..], "")).Select(match => match.Groups[1].Value).Where(name => !ServerScripts.Contains(name))];

        var run = Comments().Replace(WebContent.Text("_RunBody.cshtml").ReplaceLineEndings("\n"), "");
        _run = Fill(run[run.IndexOf("<div class=\"dt-run", StringComparison.Ordinal)..]);
    }

    /// <param name="theme">"light" or "dark"; null follows the system.</param>
    public string Designer(long id, string name, string token, string? theme)
        => Page("dt-designer", name, _designerStyles, _designer.Replace("@d.Id", id.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("@d.Name", WebUtility.HtmlEncode(name)), _designerScripts, token, theme);

    /// <summary>What a print looks like on the paper, with the buttons for it.</summary>
    public string Print(long id, string name, string token, string? theme)
        => Page("dt-print", name, ["/css/output.css"], _run.Replace("@d.Id", id.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("@d.Name", WebUtility.HtmlEncode(name)), ["/js/dt-engine.js", "/js/dt-pdf.js", "/js/output.js", "/js/output.native.js"], token, theme);

    /// <remarks>The page is made in German; its own scripts say it in the language of the program (docs/HOST.md in MatCan). Without a look (data-look) and in the compact density the page has the colours and sizes of MatDesktop, which are made from the same tokens.</remarks>
    private string Page(string kind, string title, IEnumerable<string> styles, string body, IEnumerable<string> scripts, string token, string? theme) => $"""
        <!DOCTYPE html>
        <html lang="de" data-app="matcan" data-density="compact"{Theme(theme)} class="{kind}-page"
              data-dlg-ok="OK" data-dlg-cancel="Abbrechen" data-dlg-close="Schließen" data-dlg-confirm="Bitte bestätigen" data-dlg-notice="Hinweis" data-dlg-input="Eingabe"
              data-msg-required="Bitte fülle dieses Feld aus." data-msg-type="Bitte gib einen gültigen Wert ein." data-msg-pattern="Das Format stimmt nicht." data-copied="Kopiert">
        <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <meta name="color-scheme" content="light dark" />
            <meta name="dt-csrf" content="{token}" />
            <title>{WebUtility.HtmlEncode(title)}</title>
            {string.Join("\n    ", new[] { "/ui/matui.css", "/css/app.css", "/css/home.css", "/css/share.css", "/css/notify.css" }.Concat(styles).Append("/app/desktop.css").Select(name => $"<link rel=\"stylesheet\" href=\"{Versioned(name)}\" />"))}
            <link rel="stylesheet" href="/fonts.css" />
        </head>
        <body class="{kind}-body">
            {_sprite}
            {body}
            {string.Join("\n    ", new[] { "/app/here.js", "/ui/matui.js", "/app/desktop.js", "/js/dt-text.js", "/js/dt-text.en.js", "/js/dt-text.program.js", "/js/app.js" }.Concat(scripts).Select(name => $"<script src=\"{Versioned(name)}\"></script>"))}
        </body>
        </html>
        """;

    private static string Theme(string? theme) => theme is "light" or "dark" ? $" data-theme=\"{theme}\"" : "";

    private string Versioned(string name) => $"{name}?v={(name.StartsWith("/app/", StringComparison.Ordinal) ? "app" : _web.TagOf(name[1..]) ?? throw new InvalidOperationException($"MatCan has no {name}."))}";

    private string Text(string name) => System.Text.Encoding.UTF8.GetString(_web.Read(name)!).TrimStart('\uFEFF');

    /// <summary>What Razor would write. Whatever is not known here stays with its @ and fails the test that looks for one.</summary>
    private static string Fill(string markup)
    {
        markup = ToolIcons().Replace(markup, """<svg class="mat-icon" aria-hidden="true" focusable="false"><use href="#dt-i-$1"></use></svg>""");
        markup = Icons().Replace(markup, match => $"""<svg class="mat-icon{(match.Groups[2].Success ? " " + match.Groups[2].Value : "")}" aria-hidden="true" focusable="false"><use href="#mat-i-{match.Groups[1].Value}"></use></svg>""");
        foreach (var (razor, value) in new[]
        {
            ("@(edit ? \"true\" : \"false\")", "true"), (" readonly=\"@(!edit)\"", ""), ("@(Model.AiVisible ? \"true\" : \"false\")", "false"), ("@back", "/Designs/Edit/@d.Id"), ("@Model.BrandHref", "/Brand"),
            ("@Model.PayloadUrl", "/api/outputs/adhoc"), (" data-output-id=\"@Model.OutputId\"", ""), ("@(Model.Adhoc ? \"true\" : \"false\")", "true"), ("@(Model.Adhoc ? \"Druckansicht\" : \"Serienausgabe\")", "Druckansicht"),
            ("@Model.BackHref", "/Designs/@d.Id/Designer"), ("@Model.Title", "@d.Name")
        }) markup = markup.Replace(razor, value, StringComparison.Ordinal);
        return markup;
    }

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline)]
    private static partial Regex Comments();
    [GeneratedRegex(@"@if \(edit\)\s*\{(.*?)\n\s*\}\s*else\s*\{.*?\n\s*\}", RegexOptions.Singleline)]
    private static partial Regex OnlyForEditors();
    [GeneratedRegex(@"@if \(!edit\)\s*\{.*?\n\s*\}", RegexOptions.Singleline)]
    private static partial Regex OnlyForGuests();
    [GeneratedRegex(@"ViewData\[""Styles""\] = edit \? new\[\] \{([^}]*)\}")]
    private static partial Regex EditorStyles();
    [GeneratedRegex(@"/css/[a-z0-9-]+\.css")]
    private static partial Regex StyleNames();
    [GeneratedRegex(@"<script src=""~(/js/[^""]+)""")]
    private static partial Regex ScriptNames();
    [GeneratedRegex(@"@Ui\.ToolIcon\(""([a-z0-9-]+)""\)")]
    private static partial Regex ToolIcons();
    [GeneratedRegex(@"@Ui\.Icon\(""([a-z0-9-]+)""(?:, ""([^""]+)"")?\)")]
    private static partial Regex Icons();
}
