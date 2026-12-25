using System.Diagnostics;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Editor;
using MatCanDesktop.Core.Infrastructure;

// EditorHost <data folder> <design folder>: prints the address to enter and one line for everything the editor asks of the program. Ends with its input.
var watch = Stopwatch.StartNew();
Directory.CreateDirectory(args[0]);
await using var app = new MatCanApp(new AppPaths(args[0]) { IsSeparate = true }, "test");
app.UseFolder(args[1]);
await app.StartEditorAsync(new ConsoleHost(Path.Combine(args[0], "saved")));
var started = watch.ElapsedMilliseconds;
var templates = app.Templates.Families.Count;
var afterTemplates = watch.ElapsedMilliseconds;
var pictures = app.Library.Pictures.BuiltIn.Count();
Console.WriteLine($"ENTER {app.Editor.Enter("/")}");
Console.WriteLine($"TIMES started {started} ms, {templates} families {afterTemplates - started} ms, {pictures} pictures {watch.ElapsedMilliseconds - afterTemplates} ms");
while (await Console.In.ReadLineAsync() is { } line)
    if (line.StartsWith("new ", StringComparison.Ordinal)) Console.WriteLine($"ENTER {app.Editor.AddressOf(app.Library.Create(line[4..], null, null, null))}");
    else if (line.StartsWith("template ", StringComparison.Ordinal)) Console.WriteLine($"ENTER {app.Editor.AddressOf(app.Library.UseTemplate(app.Templates.Families.SelectMany(family => family.Variants).First(template => template.TemplateKey == line[9..]).Id))}");
    else if (line.StartsWith("open ", StringComparison.Ordinal)) Console.WriteLine($"ENTER {app.Editor.AddressOf(long.Parse(line[5..], System.Globalization.CultureInfo.InvariantCulture))}");
    else if (line == "leave") Console.WriteLine($"ASKED {app.Editor.AskToLeave()}");
    else if (line.StartsWith("theme ", StringComparison.Ordinal)) app.Editor.Theme = line[6..] is "system" ? null : line[6..];

internal sealed class ConsoleHost(string saved) : IEditorHost
{
    public void Leave(EditorExit exit, long? design) => Console.WriteLine($"LEAVE {exit} {design}");
    public void Stay() => Console.WriteLine("STAY");
    public void Report(EditorState state) => Console.WriteLine($"STATE {state.Design} {state.IsSaved}");
    public Task SaveAsync(string name, byte[] content) => WriteAsync("SAVE", name, content);
    public Task PrintAsync(string name, byte[] pdf) => WriteAsync("PRINT", name, pdf);

    public Task<IReadOnlyList<PickedFile>> PickAsync(string accept, bool isMultiple)
    {
        Console.WriteLine($"PICK {isMultiple} {accept}");
        return Task.FromResult<IReadOnlyList<PickedFile>>([new PickedFile("Mein Bild.png", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "pick.png")))]);
    }

    private async Task WriteAsync(string what, string name, byte[] content)
    {
        Directory.CreateDirectory(saved);
        await File.WriteAllBytesAsync(Path.Combine(saved, name), content);
        Console.WriteLine($"{what} {content.Length} {name}");
    }
}
