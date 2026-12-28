using System.Diagnostics;
using System.Globalization;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Editor;
using MatCanDesktop.Core.Infrastructure;
using MatCanDesktop.Core.Server;
using MatDesktop;

// EditorHost <data folder> <design folder>: prints the address to enter and one line for everything the editor asks of the program. Ends with its input.
var watch = Stopwatch.StartNew();
Directory.CreateDirectory(args[0]);
// German wherever it runs, English on request.
CoreLanguage.IsGerman = Environment.GetEnvironmentVariable("MATCAN_LANGUAGE") != "en";
CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(CoreLanguage.IsGerman ? "de-DE" : "en-GB");
await using var app = new MatCanApp(new AppPaths(args[0]) { IsSeparate = true }, "test");
app.UseFolder(args[1]);
var host = new ConsoleHost(Path.Combine(args[0], "saved"));
await app.StartEditorAsync(host);
var started = watch.ElapsedMilliseconds;
var templates = app.Templates.Families.Count;
var afterTemplates = watch.ElapsedMilliseconds;
var pictures = app.Library.Pictures.BuiltIn.Count();
Console.WriteLine($"ENTER {app.Editor.Enter("/")}");
Console.WriteLine($"TIMES started {started} ms, {templates} families {afterTemplates - started} ms, {pictures} pictures {watch.ElapsedMilliseconds - afterTemplates} ms");
PageService service = app.Editor;
var ending = new CancellationTokenSource();
while (await Console.In.ReadLineAsync() is { } line)
{
    var (word, rest) = line.IndexOf(' ') is > 0 and var at ? (line[..at], line[(at + 1)..]) : (line, "");
    // The sign-in waits for a person in the browser; the next lines go on.
    if (word == "connect") _ = Task.Run(() => ConnectAsync(rest));
    else
    {
        try { await RunAsync(word, rest); }
        catch (Exception exception) { Console.WriteLine($"REFUSED {exception.Message}"); }
    }
}

long Number(string text) => long.Parse(text, CultureInfo.InvariantCulture);
long Template(string key) => app.Templates.Families.SelectMany(family => family.Variants).First(template => template.TemplateKey == key).Id;

async Task RunAsync(string word, string rest)
{
    switch (word)
    {
        case "new": Here(app.Library.Create(rest, null, null, null)); break;
        case "template": Here(app.Library.UseTemplate(Template(rest))); break;
        case "open": Here(Number(rest)); break;
        case "leave": Console.WriteLine($"ASKED {service.AskToLeave()}"); break;
        case "press": service.Press(rest); break;
        case "option": service.Order(System.Text.Json.JsonSerializer.Deserialize<OptionOrder>(rest, System.Text.Json.JsonSerializerOptions.Web)!); break;
        case "foot": service.Order(System.Text.Json.JsonSerializer.Deserialize<FootOrder>(rest, System.Text.Json.JsonSerializerOptions.Web)!); break;
        case "dialog": service.Order(System.Text.Json.JsonSerializer.Deserialize<DialogOrder>(rest, System.Text.Json.JsonSerializerOptions.Web)!); break;
        case "print": service.Order(System.Text.Json.JsonSerializer.Deserialize<PrintOrder>(rest, System.Text.Json.JsonSerializerOptions.Web)!); break;
        case "side": service.Order(System.Text.Json.JsonSerializer.Deserialize<SideOrder>(rest, System.Text.Json.JsonSerializerOptions.Web)!); break;
        case "drop": service.Drop([.. rest.Split('|').Select(file => new PickedFile(Path.GetFileName(file), File.ReadAllBytes(file)))]); break;
        case "picture": service.AskForPicture(rest.StartsWith('"') ? System.Text.Json.JsonSerializer.Deserialize<string>(rest)! : rest); break;
        case "rename": service.Rename(rest); break;
        case "watch": service.WatchPresses(); break;
        case "theme": service.Theme = rest is "system" ? null : rest; break;
        case "server-new": await ThereAsync((await app.Server!.Client.CreateAsync(rest, null, null, null, "Vom Programm", null, null)).Id); break;
        case "server-template": await ThereAsync((await app.Server!.Client.ImportAsync(app.Library.ExportTemplate(Template(rest)), null, null)).Id); break;
        case "server-open": await ThereAsync(Number(rest)); break;
        case "server-list": Console.WriteLine($"LIST {System.Text.Json.JsonSerializer.Serialize(await app.Server!.Client.ListAsync(new ServerQuery(rest)))}"); break;
        case "disconnect":
            await app.DisconnectAsync();
            Console.WriteLine("DISCONNECTED");
            break;
    }
}

void Here(long design)
{
    service = app.Editor;
    Console.WriteLine($"ENTER {app.Editor.AddressOf(design)}");
}

async Task ThereAsync(long design)
{
    (service, var address) = await app.Server!.OpenAsync(design, false, host);
    Console.WriteLine($"DESIGN {design}");
    Console.WriteLine($"ENTER {address}");
}

async Task ConnectAsync(string address)
{
    try
    {
        var isThere = await app.ConnectAsync(address, _ => { }, new Shown(), ending.Token);
        Console.WriteLine(isThere ? $"CONNECTED {app.Server!.Name} {app.Server.Account}" : "CANCELLED");
    }
    catch (Exception exception) { Console.WriteLine($"REFUSED {exception.Message}"); }
}

internal sealed class Shown : IProgress<MatDeviceStart>
{
    public void Report(MatDeviceStart value) => Console.WriteLine($"CODE {value.UserCode} {value.VerificationUrl}");
}

internal sealed class ConsoleHost(string saved) : IEditorHost
{
    public void Leave(EditorExit exit, long? design) => Console.WriteLine($"LEAVE {exit} {design}");
    public void Lose(string message) => Console.WriteLine($"LOSE {message}");
    public void Open(Uri address) => Console.WriteLine($"OPEN {address}");
    public void Stay(string save) => Console.WriteLine($"STAY {save}");
    public void Report(EditorState state) => Console.WriteLine("STATE " + System.Text.Json.JsonSerializer.Serialize(state));
    public void Describe(EditorOptions options) => Console.WriteLine($"OPTIONS {options.N} {options.Kind} {options.Row?.Count} {options.Form?.Fields?.Count} {options.Menu?.Items?.Count}");
    public void Describe(EditorFoot foot) => Console.WriteLine($"FOOT {foot.N} {foot.Current} {foot.Count} {foot.Pages?.Count} {foot.Zoom?.Value} {foot.Snaps} {foot.Folded} {foot.Menu?.Items?.Count}");
    public void Describe(EditorDialogs dialogs) => Console.WriteLine($"DIALOGS {dialogs.N} {dialogs.Same} {dialogs.Dialogs?.Count} {dialogs.Dialogs?.LastOrDefault()?.Title} | {dialogs.Menu?.Items?.Count}");
    public void Describe(EditorPrint print) => Console.WriteLine($"PRINTVIEW {print.N} {print.State} {print.Meta} | {print.Status} | {string.Join(' ', print.Buttons?.Select(button => button?.Key) ?? [])}");
    public void Describe(EditorSide side) => Console.WriteLine($"SIDE {side.N} {side.Same} {side.Current} {side.Panel?.Id} {side.Panel?.Blocks?.Count} {side.Panel?.Form?.Fields?.Count}");
    public void Picture(string name, byte[] png, double scale, bool isMask)
    {
        var file = Path.Combine(Directory.CreateDirectory(saved).FullName, Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(file, png);
        Console.WriteLine("PICTURE " + System.Text.Json.JsonSerializer.Serialize(new { name, scale, isMask, file }, System.Text.Json.JsonSerializerOptions.Web));
    }

    public void Touch() => Console.WriteLine("TOUCH");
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
