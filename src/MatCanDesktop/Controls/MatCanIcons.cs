using Avalonia;
using MatCanDesktop.Core.Business;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>The icons of the editor, for what its page describes (the row of options, its menus). The page of a server may name one of a later MatCan: then its words stand there.</summary>
internal static class MatCanIcons
{
    private const string Mark = "MatCan.EditorIcons";

    public static void Load(MatCanApp app)
    {
        if (Application.Current is not { } application || application.Resources.ContainsKey(Mark) || app.WebFile("img/dt-icons.svg") is not { } sprite) return;
        application.Resources[Mark] = true;
        using var stream = new MemoryStream(sprite);
        MatSprite.Add(stream, "dt-i-");
    }
}
