using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using MatCan.Core.Documents;
using MatCanDesktop;
using MatCanDesktop.Browser;
using MatCanDesktop.Core.Infrastructure;
using static MatCanDesktop.Browser.ObjectiveC;

// RealWindow <empty folder for the data and the pictures>
var folder = Path.GetFullPath(args.Length > 0 ? args[0] : throw new ArgumentException("RealWindow <empty folder>"));
Directory.CreateDirectory(folder);
Environment.SetEnvironmentVariable(AppPaths.DataVariable, Path.Combine(folder, "data"));
IBrowser? browser = null;
var make = Browsers.Make;
Browsers.Make = () => browser = make();
using var limit = new Timer(_ => { Console.WriteLine("WRONG: it takes longer than 90 seconds"); Environment.Exit(3); }, null, TimeSpan.FromSeconds(90), Timeout.InfiniteTimeSpan);

if (OperatingSystem.IsWindows())
{
    var thread = new Thread(Start);
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
}
else Start();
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
    Picture(window!, "1-start");
    await window!.CreateAsync(FormatPresets.Find("business-card")!, MatCanDesktop.Controls.Target.Here);
    string Design() => Directory.Exists(window.Core.Library.Folder.Root) && Directory.GetFiles(window.Core.Library.Folder.Root, "*.dtx.json") is [var only] ? File.ReadAllText(only) : "";

    await TypeAsync("Überschrift hinzufügen", "Aus dem Fenster");
    await Task.Delay(500);
    Picture(window, "2-editor");
    if (OperatingSystem.IsMacOS())
    {
        browser!.Run("document.title = [innerWidth, innerHeight, document.visibilityState, document.hasFocus()].join(' ')");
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

    await window.OpenAsync(window.Core.Library.Designs.List()[0].Id);
    await TypeAsync("Fließtext hinzufügen", "Beim Beenden getippt");
    window.Close();
    await Until(() => !window.IsVisible, "the window closes once the design is saved");
}

// Clicks until the page is there, then types.
async Task TypeAsync(string button, string text)
{
    for (var round = 0; round < 40; round++)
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
void Picture(Window window, string name)
{
    if (!OperatingSystem.IsMacOS()) return;
    var number = (uint)Send(window.TryGetPlatformHandle()!.Handle, Selector("windowNumber"));
    var image = Native.CGWindowListCreateImage(new Rectangle(double.PositiveInfinity, double.PositiveInfinity, 0, 0), 8, number, 1);
    if (image == IntPtr.Zero) { Console.WriteLine($"no picture {name}"); return; }
    var bitmap = Send(Send(Class("NSBitmapImageRep"), Selector("alloc")), Selector("initWithCGImage:"), image);
    var data = Native.Representation(bitmap, Selector("representationUsingType:properties:"), 4, Send(Class("NSDictionary"), Selector("dictionary")));
    SendBool(data, Selector("writeToFile:atomically:"), Text(Path.Combine(folder, name + ".png")), 1, IntPtr.Zero);
}

internal static partial class Native
{
    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    public static extern IntPtr KeyEvent(IntPtr type, IntPtr selector, nuint kind, double x, double y, nuint modifiers, double time, nint window, IntPtr context, IntPtr characters, IntPtr plain, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I1)] bool isRepeat, ushort code);

    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    public static extern IntPtr Representation(IntPtr bitmap, IntPtr selector, nuint kind, IntPtr properties);

    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    public static extern IntPtr CGWindowListCreateImage(Rectangle bounds, uint option, uint window, uint image);
}
