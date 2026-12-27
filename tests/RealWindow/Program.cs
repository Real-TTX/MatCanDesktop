using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatCan.Core.Documents;
using MatCanDesktop;
using MatCanDesktop.Browser;
using MatCanDesktop.Core.Infrastructure;
using static MatCanDesktop.Browser.ObjectiveC;

// RealWindow <empty folder for the data and the pictures> [address of a MatCan server; tests/e2e/allow.mjs plays the person who allows it in the browser]
// RealWindow <empty folder> --pictures <light|dark>: the pictures of README and store
var look = args is [_, "--pictures", var wanted] ? wanted : null;
var folder = Path.GetFullPath(args.Length > 0 ? args[0] : throw new ArgumentException("RealWindow <empty folder>"));
Directory.CreateDirectory(folder);
Environment.SetEnvironmentVariable(AppPaths.DataVariable, Path.Combine(folder, "data"));
IBrowser? browser = null;
var make = Browsers.Make;
Browsers.Make = () => browser = make();
using var limit = new Timer(_ => { Console.WriteLine("WRONG: it takes longer than 150 seconds"); Environment.Exit(3); }, null, TimeSpan.FromSeconds(150), Timeout.InfiniteTimeSpan);

if (OperatingSystem.IsWindows())
{
    var thread = new Thread(Start);
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
}
else Start();
if (look is not null) return 0;
var file = Directory.GetFiles(Path.Combine(folder, "data", "Designs"), "*.dtx.json").Single();
Check(File.ReadAllText(file).Contains("Beim Beenden getippt"), "what was typed while the window closed is saved");
Console.WriteLine("ALL GOOD");
return 0;

void Start() => MatCanDesktop.Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
{
    try { await WorkAsync(); }
    catch (Exception exception)
    {
        Console.WriteLine("WRONG: " + exception);
        Environment.Exit(1);
    }
}, DispatcherPriority.Background)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);

async Task WorkAsync()
{
    MainWindow? window = null;
    await Until(() => (window = ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.OfType<MainWindow>().FirstOrDefault()) is { IsVisible: true }, "the window is there");
    if (OperatingSystem.IsMacOS())
    {
        SendVoid(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("activateIgnoringOtherApps:"), true);
        Send(window!.TryGetPlatformHandle()!.Handle, Selector("makeKeyAndOrderFront:"), IntPtr.Zero);
    }
    if (look is not null)
    {
        await PicturesAsync(window!, look);
        return;
    }
    Picture(window!, "1-start");
    await window!.CreateAsync(FormatPresets.Find("business-card")!, MatCanDesktop.Controls.Target.Here);
    // Nobody sees a window behind a locked screen, and WebKit would soon stop drawing the page.
    if (OperatingSystem.IsMacOS() && SendBool(View(), Selector("respondsToSelector:"), Selector("_setWindowOcclusionDetectionEnabled:"))) SendVoid(View(), Selector("_setWindowOcclusionDetectionEnabled:"), false);
    string Design() => Directory.Exists(window.Core.Library.Folder.Root) && Directory.GetFiles(window.Core.Library.Folder.Root, "*.dtx.json") is [var only] ? File.ReadAllText(only) : "";

    await TypeAsync(window, "Überschrift hinzufügen", "Add a heading", "Noch nicht aus dem Fenster");
    await Task.Delay(500);
    Picture(window, "2-editor");
    await OptionsAsync(window);
    await MenuAsync(window);
    if (OperatingSystem.IsMacOS())
    {
        browser!.Run("document.title = [innerWidth, innerHeight, document.visibilityState, document.hasFocus(), 'zoom button', getComputedStyle(document.getElementById('dt-zoom-in')).backgroundColor, 'standing still:', document.getAnimations().map(one => one.transitionProperty + '@' + Math.round(one.currentTime)).slice(0, 6)].join(' ')");
        await Task.Delay(300);
        Console.WriteLine($"the page: {Words(Send(View(), Selector("title")))}, hidden: {SendBool(View(), Selector("isHiddenOrHasHiddenAncestor"))}, window seen: {(Send(window.TryGetPlatformHandle()!.Handle, Selector("occlusionState")) & 2) != 0}, active: {SendBool(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("isActive"))}");
    }
    if (OperatingSystem.IsMacOS()) await MacKeysAsync(window);
    await window.GoAsync(MainWindow.Place.Designs);
    var expected = OperatingSystem.IsMacOS() ? "Eingesetzt" : "Aus dem Fenster";
    Check(!window.IsEditing && Design().Contains(expected), "leaving in the middle of typing saves");
    Check(!Design().Contains("Noch nicht"), "the text stayed open with its marked words while the window had the keys");
    await Until(() => window.Core.Library.Designs.List() is [{ Thumbnail: not null }], "the design has a picture");
    await Task.Delay(700);
    Picture(window, "3-designs");

    if (OperatingSystem.IsMacOS())
    {
        // The print window keeps this thread: another one closes it.
        var began = Stopwatch.StartNew();
        using var close = new Timer(_ => Send(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("performSelectorOnMainThread:withObject:waitUntilDone:"), Selector("abortModal"), 0, false), null, 2500, Timeout.Infinite);
        Mac.Print(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "page.pdf")));
        Check(began.ElapsedMilliseconds > 2000, "the print window was open");
    }

    if (args.Length > 1) await ServerAsync(window, args[1]);
    await window.OpenAsync(window.Core.Library.Designs.List()[0].Id);
    await TypeAsync(window, "Fließtext hinzufügen", "Add body text", "Beim Beenden getippt");
    // On a Mac by its key: that comes out of the page, too.
    if (OperatingSystem.IsMacOS()) await Hand.KeyAsync("q", Hand.With.Command);
    else window.Close();
    await Until(() => !window.IsVisible, "the window closes once the design is saved");
}

// Pages with something in them, and the editor with a flyer where one text is chosen.
async Task PicturesAsync(MainWindow window, string look)
{
    window.Core.Theme = look;
    App.UseTheme(look);
    var library = window.Core.Library;
    long Template(string slug) => library.Templates.Families.SelectMany(family => family.Variants).First(row => library.Templates.SlugOf(row.Id) == slug).Id;
    foreach (var slug in new[] { "etikett-rund-sonne", "brunch-pastell", "gartenparty-blumenkranz", "flyer-weinfest-typo-plakat", "danke-blumen", "flyer-konzert-retro", "cocktailparty-tropisch", "flyer-flohmarkt-pastell", "facebook-cover-hofladen" }) library.UseTemplate(Template(slug));
    foreach (var (place, name) in new[] { (MainWindow.Place.Start, "start"), (MainWindow.Place.Designs, "designs"), (MainWindow.Place.Templates, "templates") })
    {
        await window.GoAsync(place);
        Widen();
        await Task.Delay(2500);
        Picture(window, $"{name}-{look}");
    }
    await window.UseTemplateAsync(Template("flyer-konzert-retro"), MatCanDesktop.Controls.Target.Here);
    await Until(() => window.IsEditing, "the editor is open");
    Widen();
    await Task.Delay(4000);
    browser!.Run("""
        (async () => {
          [...document.querySelectorAll('#dt-rail button')].find((button) => /^(Elemente|Elements)$/.test(button.innerText.trim()))?.click();
          await new Promise((done) => setTimeout(done, 800));
          const page = document.getElementById('dt-page').getBoundingClientRect(), x = page.left + page.width * 0.15, y = page.top + page.height * 0.25;
          for (const kind of ['pointerdown', 'pointerup']) document.elementFromPoint(x, y).dispatchEvent(new PointerEvent(kind, { bubbles: true, cancelable: true, clientX: x, clientY: y, pointerId: 1, isPrimary: true, button: 0, buttons: kind === 'pointerdown' ? 1 : 0 }));
        })()
        """);
    await Task.Delay(2500);
    Picture(window, $"editor-{look}");
    window.Close();
    await Until(() => !window.IsVisible, "the window closes");

    // Also wider than the screen: a disconnected session has a small one, and Windows cuts the window back to it. SWP_NOZORDER, SWP_NOACTIVATE, SWP_NOSENDCHANGING.
    void Widen()
    {
#if WINDOWS
        Native.SetWindowPos(window.TryGetPlatformHandle()!.Handle, IntPtr.Zero, 0, 0, 1280, 820, 0x4 | 0x10 | 0x400);
#endif
    }
}

// The menu of the title bar lies above the page: as a window of its own, since nothing of this one can.
async Task MenuAsync(MainWindow window)
{
    var button = window.GetVisualDescendants().OfType<MatCanDesktop.Controls.EditorBar>().Single().GetVisualDescendants().OfType<Button>().Single(item => item.Flyout is MatDesktop.MatFreshMenu);
    var menu = (MatDesktop.MatFreshMenu)button.Flyout!;
    await Until(() => button.IsEnabled, "the page has told its menu");
    menu.ShowAt(button);
    await Task.Delay(700);
    var entry = menu.Entries.OfType<MenuItem>().First();
    var over = TopLevel.GetTopLevel(entry);
    Check(over is not null && over != window && entry.Bounds is { Width: > 100, Height: > 20 }, $"the menu lies above the page ({over?.GetType().Name}, {entry.Bounds})");
    Picture(over!, "2-menu");
    menu.Hide();
}

// The row above the design belongs to the window, the text to the page. It stays open with its marked words while the window has the keys, and gets them back.
async Task OptionsAsync(MainWindow window)
{
    var row = window.GetVisualDescendants().OfType<MatCanDesktop.Controls.OptionRow>().Single();
    MatCanDesktop.Core.Editor.EditorControl? Of(Func<MatCanDesktop.Core.Editor.EditorControl, bool> which) => row.Options?.Row?.FirstOrDefault(control => control is not null && which(control));
    MatCanDesktop.Core.Editor.EditorControl? Bold() => Of(control => control.Icon == "bold");
    MatCanDesktop.Core.Editor.EditorControl? Color() => Of(control => control.Kind == "colour");
    MatCanDesktop.Core.Editor.EditorControl? Size() => Of(control => control.Kind == "size");
    Button Shown(string name) => row.GetVisualDescendants().OfType<Button>().First(button => Avalonia.Automation.AutomationProperties.GetName(button) == name);
    await Until(() => row.IsVisible && Bold() is not null && Color() is not null && Size() is not null, "the row of a text is in the window");
    browser!.Run("document.execCommand('selectAll')");
    await Task.Delay(300);

    var before = Bold()!.On;
    Shown(Bold()!.Name).RaiseEvent(new(Button.ClickEvent));
    await Until(() => Bold() is { On: "true" or "false" } now && now.On != before, "the marked words change their weight");

    Shown(Color()!.Name).RaiseEvent(new(Button.ClickEvent));
    await Until(() => row.Form is not null, "the colours open");
    await Task.Delay(500);
    var over = TopLevel.GetTopLevel(row.Form!);
    Check(over is not null && over != window && row.Form!.Bounds is { Width: > 200, Height: > 100 }, $"they lie above the page ({over?.GetType().Name}, {row.Form!.Bounds.Size})");
    row.Form!.Fill(row.Form.Form.Fields[0].Key, "#c81e1e");
    await Until(() => Color()!.Value.ToString() == "#c81e1e", "the marked words have the colour");
    Picture(over!, "2-colours");
    row.Close();
    await Until(() => !row.IsOpen && !row.HasKeys, "the colours close");

    // A number typed in the window: every letter counts at once, Enter gives the keys back.
    var size = row.GetVisualDescendants().OfType<MatDesktop.MatNumberField>().Single();
    size.Focus();
    Check(row.IsTyping, "the size has the keys");
    size.Text = "21";
    await Until(() => Size()!.Value.ToString() == "21", "the marked words have the size");
    size.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
    await Until(() => !row.HasKeys, "Enter gives the keys back");
    await Task.Delay(300);
    Picture(window, "2-options");
    // Only a text that is still open, with its words still marked, takes this in their place. That it did, the design says in the end.
    browser!.Run("document.activeElement.isContentEditable && document.execCommand('insertText', false, 'Aus dem Fenster')");
    await Task.Delay(700);
    Picture(window, "2-replaced");
}

// The page has every key with Cmd first, the menu bar only what the page leaves alone. Both together must do it, and only once. A text is open in the editor before and after.
async Task MacKeysAsync(MainWindow window)
{
    if (!Hand.HasKeys)
    {
        Console.WriteLine("the screen is locked: the window only pretends to be the active one");
        Hand.Pretend(window);
        await Task.Delay(500);
    }
    Console.WriteLine($"menu: {Menu(Send(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("mainMenu")))}");
    browser!.TakeFocus();
    var wrong = 0;
    async Task See(string what, string expected, Func<Task<string>> ask)
    {
        var found = "";
        for (var began = Stopwatch.StartNew(); began.Elapsed < TimeSpan.FromSeconds(2) && (found = await ask()) != expected;) await Task.Delay(100);
        if (found != expected) wrong++;
        Console.WriteLine(found == expected ? $"good: {what}" : $"WRONG: {what}: \"{found}\" instead of \"{expected}\"");
    }
    async Task Heard(string expected)
    {
        await See("the page has heard each of them once", expected, () => AskAsync("Object.entries(heard).map((one) => one.join(' ')).join(', ')"));
        await AskAsync("(() => { for (const kind in heard) heard[kind] = 0; return 'forgotten'; })()");
    }
    Task<string> Copied() => Task.FromResult(Clipboard() ?? "");
    await AskAsync("(() => { window.heard = { copy: 0, cut: 0, paste: 0 }; for (const kind in heard) window.addEventListener(kind, () => heard[kind]++, true); return 'listens'; })()");

    // The words of the design: the editor does the work itself, but only when the browser tells it to copy, cut or paste.
    Task<string> Text() => AskAsync("document.activeElement.isContentEditable ? document.activeElement.innerText.trim() : 'no text is open'");
    await See("a text is open", "Aus dem Fenster", Text);
    SetClipboard("vorher");
    await Hand.KeyAsync("a", Hand.With.Command);
    await See("Cmd+A selects the text", "Aus dem Fenster", () => AskAsync("getSelection().toString().trim()"));
    await Hand.KeyAsync("c", Hand.With.Command);
    await See("Cmd+C copies it", "Aus dem Fenster", Copied);
    SetClipboard("vorher");
    await Hand.KeyAsync("x", Hand.With.Command);
    await See("Cmd+X takes it along", "Aus dem Fenster", Copied);
    await See("and out of the design", "", Text);
    SetClipboard("Eins,");
    await Hand.KeyAsync("v", Hand.With.Command);
    await See("Cmd+V pastes once", "Eins,", Text);
    await Hand.KeyAsync("v", Hand.With.Command);
    await See("and once more", "Eins,Eins,", Text);
    await Hand.KeyAsync("z", Hand.With.Command);
    await See("Cmd+Z takes back one step", "Eins,", Text);
    await Hand.KeyAsync("z", Hand.With.Command | Hand.With.Shift);
    await See("Shift+Cmd+Z brings it back", "Eins,Eins,", Text);
    await Heard("copy 1, cut 1, paste 2");
    Picture(window, "2-pasted");

    // A plain field of the page: there the browser does everything.
    await Hand.KeyAsync("escape");
    Task<string> Field() => AskAsync("document.activeElement.id === 'plain-field' ? document.activeElement.value : 'no field is open'");
    await AskAsync("""
        (async () => {
          [...document.querySelectorAll('#dt-rail button')].find((button) => /^(Elemente|Elements)$/.test(button.innerText.trim())).click();
          await new Promise((done) => setTimeout(done, 800));
          const field = [...document.querySelectorAll('.dt-panel input')].find((one) => one.offsetParent && /search|text/.test(one.type));
          field.id = 'plain-field';
          field.focus();
          document.execCommand('insertText', false, 'Kreis');
          return 'there';
        })()
        """);
    await See("a field is open", "Kreis", Field);
    SetClipboard("vorher");
    await Hand.KeyAsync("a", Hand.With.Command);
    await Hand.KeyAsync("c", Hand.With.Command);
    await See("Cmd+A and Cmd+C copy its words", "Kreis", Copied);
    SetClipboard("vorher");
    await Hand.KeyAsync("x", Hand.With.Command);
    await See("Cmd+X takes them along", "Kreis", Copied);
    await See("and out of the field", "", Field);
    SetClipboard("Stern,");
    await Hand.KeyAsync("v", Hand.With.Command);
    await See("Cmd+V pastes once", "Stern,", Field);
    await Hand.KeyAsync("v", Hand.With.Command);
    await See("and once more", "Stern,Stern,", Field);
    await Hand.KeyAsync("z", Hand.With.Command);
    await See("Cmd+Z takes back one step", "Stern,", Field);
    await Hand.KeyAsync("z", Hand.With.Command | Hand.With.Shift);
    await See("Shift+Cmd+Z brings it back", "Stern,Stern,", Field);
    await Heard("copy 1, cut 1, paste 2");

    // An element of the design.
    Task<string> Elements() => AskAsync("DtDesigner.app.page().elements.length + ', chosen ' + DtDesigner.app.sel.length");
    async Task<string> Count() => (await Elements()).Split(',')[0];
    await AskAsync("(() => { document.getElementById('dt-viewport').focus(); DtDesigner.app.select([]); return 'left'; })()");
    await See("nothing is chosen", "1, chosen 0", Elements);
    await Hand.KeyAsync("a", Hand.With.Command);
    await See("Cmd+A chooses the element", "1, chosen 1", Elements);
    await Hand.KeyAsync("c", Hand.With.Command);
    await Hand.KeyAsync("v", Hand.With.Command);
    await See("Cmd+C and Cmd+V make one more", "2, chosen 1", Elements);
    await Hand.KeyAsync("d", Hand.With.Command);
    await See("Cmd+D makes one more", "3, chosen 1", Elements);
    await Hand.KeyAsync("z", Hand.With.Command);
    await See("Cmd+Z takes back only that one", "2", Count);
    await Hand.KeyAsync("z", Hand.With.Command | Hand.With.Shift);
    await See("Shift+Cmd+Z brings back only that one", "3", Count);
    await AskAsync("(() => { const app = DtDesigner.app; app.select([app.page().elements[2].id]); return 'chosen'; })()");
    await Hand.KeyAsync("x", Hand.With.Command);
    await See("Cmd+X takes one away", "2, chosen 0", Elements);
    for (var step = 0; step < 3; step++) await Hand.KeyAsync("z", Hand.With.Command);
    await See("three times Cmd+Z are three steps", "1", Count);
    await Heard("copy 1, cut 1, paste 1");

    await Hand.KeyAsync("j", Hand.With.Command);
    await Hand.KeyAsync("a", Hand.With.Command);
    await Hand.KeyAsync("enter");
    await See("a key nobody wants does no harm, and Enter opens the text again", "Eins,Eins,", Text);
    SetClipboard("Eingesetzt");
    await Hand.KeyAsync("a", Hand.With.Command);
    await Hand.KeyAsync("v", Hand.With.Command);
    await See("what is pasted takes the place of what is selected", "Eingesetzt", Text);
    Check(wrong == 0, wrong == 0 ? "every key with Cmd does its work once" : $"{wrong} checks of the keys have failed");
}

// Runs an expression in the page. Its title carries the answer, because WKWebView would need a block for it.
async Task<string> AskAsync(string expression)
{
    var id = Guid.NewGuid().ToString("N")[..8];
    browser!.Run($$"""(async () => { let answer; try { answer = String(await ({{expression}})); } catch (error) { answer = 'error ' + error; } document.title = '{{id}} ' + answer; })()""");
    for (var began = Stopwatch.StartNew(); began.Elapsed < TimeSpan.FromSeconds(5); await Task.Delay(30))
        if (Words(Send(View(), Selector("title"))) is { } title && title.StartsWith(id, StringComparison.Ordinal)) return title[8..].Trim();
    return "no answer";
}

IntPtr View() => (IntPtr)browser!.GetType().GetField("_view", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(browser)!;

// The same with a design of the server: another address in the same view.
async Task ServerAsync(MainWindow window, string address)
{
    Check(await window.Core.ConnectAsync(address, page => Console.WriteLine($"ALLOW {page}"), new Progress<MatDesktop.MatDeviceStart>(), CancellationToken.None), "connected to the server");
    var server = window.Core.Server!;
    var place = (await server.ReadPlacesAsync())[0];
    await window.CreateAsync(FormatPresets.Find("business-card")!, new MatCanDesktop.Controls.Target(place.Id, null, place.Name));
    await TypeAsync(window, "Überschrift hinzufügen", "Add a heading", "Vom Fenster zum Server");
    await Task.Delay(500);
    Picture(window, "4-server-editor");
    await window.GoAsync(MainWindow.Place.Server);
    Check(!window.IsEditing, "the editor of the server leaves");
    MatCanDesktop.Core.Server.ServerItem? made = null;
    for (var round = 0; round < 40 && made?.Picture is null; round++)
    {
        await Task.Delay(250);
        made = (await server.Client.ListAsync(new("space", place.Id))).Items.FirstOrDefault(item => !item.IsFolder);
    }
    Check(made?.Picture is not null, "the design is in the list of the server, with a picture");
    Check(System.Text.Encoding.UTF8.GetString(await server.Client.ExportAsync(made!.Id)).Contains("Vom Fenster zum Server"), "what was typed is at the server");
    await Task.Delay(700);
    Picture(window, "5-server");
    await window.Core.DisconnectAsync();
}

// Clicks until the page is there, then types.
// The page speaks the language of the system; that of an older server only German.
async Task TypeAsync(MainWindow window, string button, string english, string text)
{
    var head = window.GetVisualDescendants().OfType<MatCanDesktop.Controls.EditorBar>().Single();
    for (var round = 0; round < 80 && head.State is not { CanUndo: true }; round++)
    {
        browser?.Run($$"""
            (() => {
              if (window.isTyped) return;
              const named = (name) => [...document.querySelectorAll('button')].find((button) => button.innerText.trim() === name && button.offsetParent);
              const add = named('{{button}}') ?? named('{{english}}');
              if (!add) { named('Text')?.click(); return; }
              add.click();
              window.isTyped = true;
              setTimeout(() => document.execCommand('insertText', false, '{{text}}'), 400);
            })()
            """);
        await Task.Delay(250);
    }
    Check(head.State is { CanUndo: true }, "there is a new text in the design");
    // The words come a moment after it.
    await Task.Delay(700);
}

static async Task Until(Func<bool> isSo, string what)
{
    for (var began = Stopwatch.StartNew(); !isSo() && began.Elapsed < TimeSpan.FromSeconds(20);) await Task.Delay(100);
    Check(isSo(), what);
}

static void Check(bool isSo, string what)
{
    if (!isSo) throw new InvalidOperationException(what);
    Console.WriteLine("good: " + what);
}

static string Menu(IntPtr menu)
{
    if (menu == IntPtr.Zero) return "-";
    var texts = new List<string>();
    for (var at = 0; at < Send(menu, Selector("numberOfItems")); at++)
    {
        var item = Send(menu, Selector("itemAtIndex:"), at);
        texts.Add(Words(Send(item, Selector("title"))) + " " + Words(Send(item, Selector("keyEquivalent"))) + (Send(item, Selector("submenu")) is var sub && sub != IntPtr.Zero ? $"({Menu(sub)})" : ""));
    }
    return string.Join(", ", texts);
}

static string? Words(IntPtr text) => System.Runtime.InteropServices.Marshal.PtrToStringUTF8(Send(text, Selector("UTF8String")));

static string? Clipboard() => System.Runtime.InteropServices.Marshal.PtrToStringUTF8(Send(Send(Send(Class("NSPasteboard"), Selector("generalPasteboard")), Selector("stringForType:"), Text("public.utf8-plain-text")), Selector("UTF8String")));

static void SetClipboard(string text)
{
    var board = Send(Class("NSPasteboard"), Selector("generalPasteboard"));
    Send(board, Selector("clearContents"));
    SendBool(board, Selector("setString:forType:"), Text(text), Text("public.utf8-plain-text"), IntPtr.Zero);
}

// Of its own window a program may always take a picture.
void Picture(TopLevel window, string name)
{
#if WINDOWS
    var handle = window.TryGetPlatformHandle()!.Handle;
    Native.GetWindowRect(handle, out var place);
    using var picture = new System.Drawing.Bitmap(Math.Max(1, place.Right - place.Left), Math.Max(1, place.Bottom - place.Top));
    using (var graphics = System.Drawing.Graphics.FromImage(picture))
    {
        var canvas = graphics.GetHdc();
        Native.PrintWindow(handle, canvas, 2);
        graphics.ReleaseHdc(canvas);
    }
    picture.Save(Path.Combine(folder, name + ".png"));
#else
    if (!OperatingSystem.IsMacOS()) return;
    var number = (uint)Send(window.TryGetPlatformHandle()!.Handle, Selector("windowNumber"));
    var image = Native.CGWindowListCreateImage(new Rectangle(double.PositiveInfinity, double.PositiveInfinity, 0, 0), 8, number, 1);
    if (image == IntPtr.Zero) { Console.WriteLine($"no picture {name}"); return; }
    var bitmap = Send(Send(Class("NSBitmapImageRep"), Selector("alloc")), Selector("initWithCGImage:"), image);
    var data = Native.Representation(bitmap, Selector("representationUsingType:properties:"), 4, Send(Class("NSDictionary"), Selector("dictionary")));
    SendBool(data, Selector("writeToFile:atomically:"), Text(Path.Combine(folder, name + ".png")), 1, IntPtr.Zero);
#endif
}

internal static partial class Native
{
#if WINDOWS
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr window, IntPtr canvas, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr window, IntPtr after, int left, int top, int width, int height, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr window, out Place place);

    public struct Place { public int Left, Top, Right, Bottom; }
#endif

    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    public static extern IntPtr Representation(IntPtr bitmap, IntPtr selector, nuint kind, IntPtr properties);

    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    public static extern IntPtr CGWindowListCreateImage(Rectangle bounds, uint option, uint window, uint image);
}
