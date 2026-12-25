using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using MatCan.Core.Documents;
using MatCanDesktop.Browser;
using MatCanDesktop.Controls;
using MatCanDesktop.Pages;
using Xunit;

namespace MatCanDesktop.Tests;

/// <summary>The whole way through the window without a screen. MATCAN_SHOTS = a folder for pictures of every page.</summary>
public sealed class WindowTests
{
    private static string? Shots => Environment.GetEnvironmentVariable("MATCAN_SHOTS") is { Length: > 0 } folder ? Directory.CreateDirectory(folder).FullName : null;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task From_a_format_to_the_editor_and_back(string language)
    {
        await using var app = new TestApp();
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        // With a result, or nobody waits for the end of it.
        Exception? wrong = null;
        await session.Dispatch(async () =>
        {
            try { await RunAsync(); }
            catch (Exception exception) { wrong = exception; }
            return true;
        }, CancellationToken.None);
        // Thrown out here: a session that ends with an exception may wait for ever.
        if (wrong is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(wrong);

        async Task RunAsync()
        {
            App.UseLanguage(language);
            var isGerman = language == "de";
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS_THEME") == "dark") Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            Browsers.Make = () => new FakeBrowser();
            MainWindow.LeaveTime = TimeSpan.FromSeconds(5);
            var core = app.Core;
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater);
            window.Show();
            Assert.IsType<StartPage>(window.Current);
            await Shot("1-start-empty");

            // The menu is there from the first start, every page of it leads somewhere and the version is readable.
            var menu = Assert.Single(window.GetVisualDescendants().OfType<MatDesktop.MatNav>());
            Assert.True(menu.IsEffectivelyVisible);
            Assert.DoesNotContain(Assert.IsType<TextBlock>(menu.VersionButton.Content).TextLayout.TextLines, line => line.HasCollapsed);
            await window.GoAsync(MainWindow.Place.Designs);
            await Until(() => Texts(window).Contains(isGerman ? "Noch keine Designs" : "No designs yet"));
            await Shot("2-designs-empty");

            // A format opens the editor; a design nobody changes leaves nothing behind.
            await window.CreateAsync(FormatPresets.Find("business-card")!);
            Assert.True(window.IsEditing && menu.IsFolded);
            var browser = FakeBrowser.Last!;
            await Until(() => browser.IsListening);
            Assert.Contains(isGerman ? "Unbenannt – Visitenkarte" : "Untitled – Business card", WebUtility(browser.Html));
            await Shot("3-editor");
            await window.GoAsync(MainWindow.Place.Templates);
            Assert.False(window.IsEditing || menu.IsFolded);
            Assert.Empty(core.Library.Designs.List());

            var templates = Assert.IsType<TemplatesPage>(window.Current);
            await Shot("4-templates");
            Assert.InRange(templates.Tiles.Count, 20, 100);
            templates.Choose("Hochzeit");
            templates.Search.Text = "karte";
            await Shot("5-templates-search");
            Assert.NotEmpty(templates.Tiles);
            window.Show(new TemplatePage(window, core.Templates.Families.First(family => family.Variants.Count > 2)));
            await Shot("6-template");
            Assert.IsType<TemplatePage>(window.Current).Use();
            await Until(() => browser.IsListening && window.IsEditing);
            var design = Assert.Single(core.Library.Designs.List());

            // What cannot be saved keeps the editor open, and the window as well.
            browser.OnLeave = page => page.PostAsync("/app/stay");
            var going = window.GoAsync(MainWindow.Place.Brand);
            await Until(() => going.IsCompleted || browser.Problem is not null);
            Assert.Null(browser.Problem);
            Assert.True(window.IsEditing);
            window.Close();
            await Pause();
            Assert.True(window.IsVisible && window.IsEditing);
            browser.OnLeave = page => page.GetAsync("/app/left");

            // The links of the editor lead to the pages of the program.
            await browser.GetAsync($"/Designs/Edit/{design.Id}?tab=history");
            await Until(() => window.Current is DetailsPage);
            Assert.False(window.IsEditing);
            foreach (var family in core.Templates.Families.Skip(3).Take(7)) core.Library.UseTemplate(family.First.Id);
            var row = core.Library.Designs.Read(design.Id)!;
            core.Library.Designs.Save(design.Id, row.Revision, row.DocumentJson.Replace("\"name\":\"", "\"name\":\"x", StringComparison.Ordinal), false);
            await Until(() => Texts(window).Contains(isGerman ? "Wiederherstellen" : "Restore"));
            await Shot("7-details");

            await window.GoAsync(MainWindow.Place.Designs);
            var designs = Assert.IsType<DesignsPage>(window.Current);
            await Until(() => designs.Tiles.Count == 8);
            designs.Tiles[0].IsTicked = designs.Tiles[1].IsTicked = true;
            await Shot("8-designs");
            Assert.Contains(isGerman ? "2 ausgewählt" : "2 selected", Texts(window));
            Buttons(window).Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == (isGerman ? "Löschen" : "Delete")).RaiseEvent(new(Button.ClickEvent));
            await Until(() => designs.Tiles.Count == 6);
            await Shot("9-deleted");
            Buttons(window).Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == (isGerman ? "Rückgängig" : "Undo")).RaiseEvent(new(Button.ClickEvent));
            await Until(() => designs.Tiles.Count == 8);
            designs.Search.Text = design.Name[..4];
            await Until(() => designs.Tiles.Count is > 0 and < 8);
            core.Library.Designs.Delete(core.Library.Designs.List()[^1].Id);
            window.Show(new TrashPage(window));
            await Until(() => Texts(window).Contains(isGerman ? "Wiederherstellen" : "Restore"));
            await Shot("10-trash");
            window.Show(new FormatsPage(window));
            await Shot("11-formats");

            await window.GoAsync(MainWindow.Place.Brand);
            var brand = Assert.IsType<BrandPage>(window.Current);
            var logo = core.Library.Pictures.Add("Logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 80\"><rect width=\"200\" height=\"80\" rx=\"20\" fill=\"#0a7590\"/><circle cx=\"40\" cy=\"40\" r=\"22\" fill=\"#fff\"/></svg>"u8.ToArray(), "Logos");
            Assert.Null(logo.Error);
            await brand.Change(kit =>
            {
                kit.Colors.AddRange(["#0a7590", "#f4b400", "#d93025"]);
                kit.Fonts.Heading = core.Library.Fonts.All()[4].Family;
                kit.Logos.Add(logo.Asset!.Key);
            });
            await Until(() => Texts(window).Contains("#f4b400"));
            await Shot("12-brand");
            await window.GoAsync(MainWindow.Place.Settings);
            await Shot("13-settings");
            await window.GoAsync(MainWindow.Place.Start);
            await Shot("14-start");
            window.Width = 860;
            await Shot("15-start-narrow");

            // Another folder: its designs, and the lists forget the old ones.
            core.UseFolder(app.Folder("NAS"));
            await Pause();
            await window.GoAsync(MainWindow.Place.Designs);
            await Until(() => Texts(window).Contains(isGerman ? "Noch keine Designs" : "No designs yet"));
            Directory.Delete(app.Folder("NAS"), recursive: true);
            window.Current!.Refresh();
            await Until(() => Texts(window).Contains(isGerman ? "Der Ordner ist gerade nicht da" : "The folder is not there right now"));
            await Shot("16-away");

            // The window closes over an open design once it is saved.
            core.UseFolder(app.Folder("Designs"));
            await window.OpenAsync(core.Library.Designs.List()[0].Id);
            await Until(() => browser.IsListening);
            window.Close();
            await Until(() => !window.IsVisible);
            Assert.False(core.Settings.Read().IsMenuFolded);

            async Task Shot(string name)
            {
                await Pause();
                if (Shots is null) return;
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(Shots, $"{language}-{name}.png"));
            }
        }
    }

    [Fact]
    public async Task The_setup_asks_for_as_little_as_it_can()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        Assert.True(await session.Dispatch(async () =>
        {
            App.UseLanguage("de");
            var setup = Setup.SetupWindow.Create(MatDesktop.MatSetupMode.Setup, @"C:\Users\Anna\AppData\Local\Programs\MatCan", null, _ => Task.CompletedTask);
            setup.Show();
            await Pause();
            if (Shots is not null) setup.CaptureRenderedFrame()!.Save(Path.Combine(Shots, "de-0-setup.png"));
            setup.GoTo(MatDesktop.MatSetupStepKind.Options);
            Assert.Equal(["shortcut"], setup.OptionValues.Where(item => item.Value).Select(item => item.Key));
            await Pause();
            if (Shots is not null) setup.CaptureRenderedFrame()!.Save(Path.Combine(Shots, "de-0-setup-options.png"));
            setup.Close();
            return true;
        }, CancellationToken.None));
    }

    [Fact]
    public void The_file_window_shows_what_a_field_of_the_editor_accepts()
    {
        Assert.Equal(["*.png", "*.jpg", "*.jpeg", "*.gif", "*.webp", "*.svg"], EditorHost.TypesOf("image/png,image/jpeg,image/gif,image/webp,image/svg+xml,.png,.jpg,.jpeg,.gif,.webp,.svg")![0].Patterns);
        Assert.Null(EditorHost.TypesOf(""));
    }

    private static string WebUtility(string html) => System.Net.WebUtility.HtmlDecode(html);
    private static IEnumerable<Button> Buttons(Window window) => window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button is not Tile);
    private static List<string?> Texts(Window window) => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text)];

    private static async Task Pause()
    {
        for (var round = 0; round < 20; round++)
        {
            await Task.Delay(20);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static async Task Until(Func<bool> isSo, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        var began = System.Diagnostics.Stopwatch.StartNew();
        while (!isSo() && began.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(50);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        if (Shots is not null) await File.AppendAllTextAsync(Path.Combine(Shots, "times.txt"), $"{DateTime.Now:mm:ss.f} {began.ElapsedMilliseconds} ms {what}\n");
        Assert.True(isSo(), what);
    }
}
