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
[Collection("language")]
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
            await window.CreateAsync(FormatPresets.Find("business-card")!, Target.Here);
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

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task The_designs_of_a_server_in_the_same_window(string language)
    {
        await using var app = new TestApp();
        await using var server = new FakeServer { IsAllowed = null };
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        Exception? wrong = null;
        await session.Dispatch(async () =>
        {
            try { await RunAsync(); }
            catch (Exception exception) { wrong = exception; }
            return true;
        }, CancellationToken.None);
        if (wrong is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(wrong);

        async Task RunAsync()
        {
            App.UseLanguage(language);
            var isGerman = language == "de";
            string Say(string german, string english) => isGerman ? german : english;
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS_THEME") == "dark") Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            Browsers.Make = () => new FakeBrowser();
            var opened = "";
            Ui.OpenExternal = address => opened = address;
            MainWindow.LeaveTime = TimeSpan.FromSeconds(5);
            var core = app.Core;
            foreach (var family in core.Templates.Families.Skip(3).Take(5))
            {
                var picture = Picture.AsPng(core.Templates.PreviewOf(family.First.Id));
                server.Designs.Add(new FakeServer.Design(server.Designs.Count + 1, family.First.Name, 10, null) { Picture = picture });
            }
            core.Library.UseTemplate(core.Templates.Families[0].First.Id);
            using var updater = new Updater(core);
            var window = new MainWindow(core, updater);
            window.Show();
            Button Named(string name) => Buttons(window).First(button => Avalonia.Automation.AutomationProperties.GetName(button) == name);
            void Click(string name) => Named(name).RaiseEvent(new(Button.ClickEvent));

            // Without a server nothing in the window speaks of one but the settings.
            await window.GoAsync(MainWindow.Place.Server);
            Assert.IsType<SettingsPage>(window.Current);
            await Shot("30-settings");
            Click(Say("Server verbinden", "Connect a server"));
            var connect = Assert.IsType<ConnectPage>(window.Current);
            await Shot("31-connect");
            connect.Address = "http://matcan.example.com";
            connect.Connect();
            await Until(() => connect.Problem?.Contains("https", StringComparison.Ordinal) == true);
            connect.Address = server.Address.ToString();
            connect.Connect();
            await Until(() => window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(text => text.Text == "WXYZ-1234"));
            Assert.Null(connect.Problem);
            Assert.Contains("code=WXYZ-1234", opened);
            await Shot("32-code");
            server.IsAllowed = true;
            await Until(() => window.Current is ServerDesignsPage { Tiles.Count: 8 });

            var designs = (ServerDesignsPage)window.Current!;
            await Shot("33-server");
            Assert.Equal("Feste", designs.Tiles[0].TileName);
            designs.Tiles[0].RaiseEvent(new(Button.ClickEvent));
            await Until(() => Texts(window).Contains("Plakat Sommerfest"));
            await Shot("34-folder");
            Click(Say("Neues Design", "New design"));
            await Shot("35-formats");
            var chooser = window.GetVisualDescendants().OfType<TargetChooser>().Single();
            Assert.Equal(new Target(10, 50, "Feste"), chooser.Chosen);
            await window.GoAsync(MainWindow.Place.Server);
            Click(Say("Zurück", "Back"));
            await Until(() => designs.Tiles.Count == 8);
            designs.Search.Text = "visitenkarte a";
            await Until(() => designs.Tiles.Count == 1);
            await Shot("36-search");
            designs.Search.Text = "";
            await Until(() => designs.Tiles.Count == 8);

            // Ticked, deleted, brought back.
            designs.Tiles[1].IsTicked = designs.Tiles[2].IsTicked = true;
            await Shot("37-ticked");
            Click(Say("Löschen", "Delete"));
            await Until(() => designs.Tiles.Count == 6);
            await Shot("38-deleted");
            window.Show(new ServerTrashPage(window));
            await Until(() => Texts(window).Contains(Say("Wiederherstellen", "Restore")));
            await Shot("39-trash");
            await window.GoAsync(MainWindow.Place.Server);
            Click(Say("Rückgängig", "Undo"));
            await Until(() => designs.Tiles.Count == 8);

            // The editor of the server, and back to where it was opened from.
            await window.OpenOnServerAsync(1);
            var browser = FakeBrowser.Last!;
            await Until(() => browser.IsListening);
            Assert.True(window.IsEditing);
            Assert.Contains("Speisekarte", browser.Html);
            await browser.GetAsync("/");
            await Until(() => !window.IsEditing);
            await window.OpenOnServerAsync(99);
            await Until(() => !window.IsEditing && window.Current is ServerDesignsPage { Problem.Length: > 0 });
            await Shot("40-gone");

            // A new design begins where the person says; the choice stays, and a template brings its picture along.
            await window.GoAsync(MainWindow.Place.Start);
            await Until(() => Texts(window).Contains(Say("Zuletzt auf dem Server", "Recently on the server")));
            await Shot("41-start");
            await window.UseTemplateAsync(core.Templates.Families[1].First.Id, new Target(20, null, "Verein"));
            await Until(() => window.IsEditing && browser.IsListening);
            Assert.Equal(20, server.Designs[^1].Space);
            Assert.NotNull(server.Designs[^1].Picture);
            await window.GoAsync(MainWindow.Place.Start);
            await Pause();
            chooser = window.GetVisualDescendants().OfType<TargetChooser>().Single();
            var box = chooser.GetVisualDescendants().OfType<ComboBox>().Single();
            Assert.Equal(3, box.ItemCount);
            box.SelectedIndex = 2;
            await window.GoAsync(MainWindow.Place.Templates);
            window.Show(new FormatsPage(window));
            await Pause();
            Assert.Equal("Verein", window.GetVisualDescendants().OfType<TargetChooser>().Single().Chosen.Name);

            // From this computer to the server and the other way.
            await window.GoAsync(MainWindow.Place.Designs);
            var here = Assert.IsType<DesignsPage>(window.Current);
            await Until(() => here.Tiles.Count == 1);
            var before = server.Designs.Count;
            MenuItem Item(Tile tile, string name) => tile.MakeMenu!().OfType<MenuItem>().First(item => (string?)item.Header == name);
            Item(here.Tiles[0], Say("Auf den Server kopieren", "Copy to the server")).Items.OfType<MenuItem>().First().RaiseEvent(new(MenuItem.ClickEvent));
            await Until(() => server.Designs.Count == before + 1 && Texts(window).Any(text => text?.Contains(Say("auch auf dem Server", "on the server too"), StringComparison.Ordinal) == true));
            await Shot("42-copied");
            await window.GoAsync(MainWindow.Place.Server);
            await Until(() => designs.Tiles.Count == 9);
            Item(designs.Tiles[1], Say("Auf diesen Computer kopieren", "Copy to this computer")).RaiseEvent(new(MenuItem.ClickEvent));
            await Until(() => core.Library.Designs.List().Count == 2);

            // Away, back, disconnected at the server, disconnected here.
            server.IsAway = true;
            window.Current!.Refresh();
            await Until(() => Texts(window).Contains(Say("Der Server antwortet nicht", "The server does not answer")));
            await Shot("43-away");
            await window.GoAsync(MainWindow.Place.Start);
            await Until(() => !Texts(window).Contains(Say("Zuletzt auf dem Server", "Recently on the server")));
            server.IsAway = false;
            await window.GoAsync(MainWindow.Place.Server);
            await Until(() => designs.Tiles.Count == 9);
            server.Disconnect();
            window.Current!.Refresh();
            await Until(() => Texts(window).Contains(Say("Die Verbindung wurde getrennt", "The connection has ended")));
            await Shot("44-lost");
            await window.GoAsync(MainWindow.Place.Settings);
            await Until(() => Texts(window).Contains(Say("Neu verbinden", "Connect again")));
            await Shot("45-settings-lost");
            await core.DisconnectAsync();
            await window.GoAsync(MainWindow.Place.Start);
            await Pause();
            Assert.False(window.GetVisualDescendants().OfType<TargetChooser>().Single().IsVisible);
            Assert.DoesNotContain("Server", Texts(window));
            window.Close();
            await Until(() => !window.IsVisible);

            async Task Shot(string name)
            {
                await Pause();
                if (Shots is null) return;
                using var frame = window.CaptureRenderedFrame();
                frame!.Save(Path.Combine(Shots, $"{language}-{name}.png"));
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
