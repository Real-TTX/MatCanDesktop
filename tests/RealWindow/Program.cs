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
    string Design() => Directory.Exists(window.Core.Library.Folder.Root) && Directory.GetFiles(window.Core.Library.Folder.Root, "*.dtx.json") is [var only] ? File.ReadAllText(only) : "";

    await TypeAsync(window, "Überschrift hinzufügen", "Aus dem Fenster");
    await Task.Delay(500);
    Picture(window, "2-editor");
    await MenuAsync(window);
    if (OperatingSystem.IsMacOS())
    {
        browser!.Run("document.title = [innerWidth, innerHeight, document.visibilityState, document.hasFocus(), 'zoom button', getComputedStyle(document.getElementById('dt-zoom-in')).backgroundColor, 'standing still:', document.getAnimations().map(one => one.transitionProperty + '@' + Math.round(one.currentTime)).slice(0, 6)].join(' ')");
        await Task.Delay(300);
        var view = (IntPtr)browser.GetType().GetField("_view", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(browser)!;
        Console.WriteLine($"the page: {Words(Send(view, Selector("title")))}, hidden: {SendBool(view, Selector("isHiddenOrHasHiddenAncestor"))}, window seen: {(Send(window.TryGetPlatformHandle()!.Handle, Selector("occlusionState")) & 2) != 0}, active: {SendBool(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("isActive"))}");
    }
    var hasKeys = OperatingSystem.IsMacOS() && SendBool(window.TryGetPlatformHandle()!.Handle, Selector("isKeyWindow"));
    if (OperatingSystem.IsMacOS()) Console.WriteLine($"has the keys: {hasKeys}, menu: {Menu(Send(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("mainMenu")))}");
    if (hasKeys)
    {
        // The keys go through the menu of the program to the page.
        Press("a");
        await Task.Delay(300);
        Press("c");
        await Until(() => Clipboard() == "Aus dem Fenster", "Cmd+C copies out of the editor");
        Send(Send(Class("NSPasteboard"), Selector("generalPasteboard")), Selector("clearContents"));
        SendBool(Send(Class("NSPasteboard"), Selector("generalPasteboard")), Selector("setString:forType:"), Text("Eingesetzt"), Text("public.utf8-plain-text"), IntPtr.Zero);
        Press("v");
        await Task.Delay(500);
        Picture(window, "2-pasted");
    }
    await window.GoAsync(MainWindow.Place.Designs);
    var expected = hasKeys ? "Eingesetzt" : "Aus dem Fenster";
    Check(!window.IsEditing && Design().Contains(expected), "leaving in the middle of typing saves");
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
    await TypeAsync(window, "Fließtext hinzufügen", "Beim Beenden getippt");
    window.Close();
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
          [...document.querySelectorAll('#dt-rail button')].find((button) => button.innerText.trim() === 'Elemente')?.click();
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
    var button = window.GetVisualDescendants().OfType<MatCanDesktop.Controls.EditorBar>().Single().GetVisualDescendants().OfType<Button>().Single(item => item.Flyout is MatCanDesktop.Controls.FreshMenu);
    var menu = (MatCanDesktop.Controls.FreshMenu)button.Flyout!;
    await Until(() => button.IsEnabled, "the page has told its menu");
    menu.ShowAt(button);
    await Task.Delay(700);
    var entry = menu.Entries.OfType<MenuItem>().First();
    var over = TopLevel.GetTopLevel(entry);
    Check(over is not null && over != window && entry.Bounds is { Width: > 100, Height: > 20 }, $"the menu lies above the page ({over?.GetType().Name}, {entry.Bounds})");
    Picture(over!, "2-menu");
    menu.Hide();
}

// The same with a design of the server: another address in the same view.
async Task ServerAsync(MainWindow window, string address)
{
    Check(await window.Core.ConnectAsync(address, page => Console.WriteLine($"ALLOW {page}"), new Progress<MatDesktop.MatDeviceStart>(), CancellationToken.None), "connected to the server");
    var server = window.Core.Server!;
    var place = (await server.ReadPlacesAsync())[0];
    await window.CreateAsync(FormatPresets.Find("business-card")!, new MatCanDesktop.Controls.Target(place.Id, null, place.Name));
    await TypeAsync(window, "Überschrift hinzufügen", "Vom Fenster zum Server");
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
async Task TypeAsync(MainWindow window, string button, string text)
{
    var head = window.GetVisualDescendants().OfType<MatCanDesktop.Controls.EditorBar>().Single();
    for (var round = 0; round < 80 && head.State is not { CanUndo: true }; round++)
    {
        browser?.Run($$"""
            (() => {
              if (window.isTyped) return;
              const named = (name) => [...document.querySelectorAll('button')].find((button) => button.innerText.trim() === name && button.offsetParent);
              const add = named('{{button}}');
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

static void Press(string key)
{
    // NSEventTypeKeyDown with Cmd.
    var application = Send(Class("NSApplication"), Selector("sharedApplication"));
    var press = Native.KeyEvent(Class("NSEvent"), Selector("keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"), 10, 0, 0, 1 << 20, 0, 0, IntPtr.Zero, Text(key), Text(key), false, 0);
    Check(SendBool(Send(application, Selector("mainMenu")), Selector("performKeyEquivalent:"), press), $"the menu takes Cmd+{key.ToUpperInvariant()}");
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
    public static extern IntPtr KeyEvent(IntPtr type, IntPtr selector, nuint kind, double x, double y, nuint modifiers, double time, nint window, IntPtr context, IntPtr characters, IntPtr plain, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I1)] bool isRepeat, ushort code);

    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    public static extern IntPtr Representation(IntPtr bitmap, IntPtr selector, nuint kind, IntPtr properties);

    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    public static extern IntPtr CGWindowListCreateImage(Rectangle bounds, uint option, uint window, uint image);
}
