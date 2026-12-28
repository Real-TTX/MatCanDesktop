using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using MatCan.Core.Documents;
using MatDesktop;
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
            Assert.True(window.IsEditing && !menu.IsEffectivelyVisible);
            var browser = FakeBrowser.Last!;
            await Until(() => browser.IsListening);
            var fresh = isGerman ? "Unbenannt – Visitenkarte" : "Untitled – Business card";
            Assert.Contains(fresh, WebUtility(browser.Html));

            // The title bar belongs to the design: its name, how it is saved, and what the page can do.
            var head = window.GetVisualDescendants().OfType<EditorBar>().Single();
            await Until(() => head.DesignName == fresh);
            Assert.Equal(isGerman ? "Gespeichert" : "Saved", head.SaveText);
            await Shot("3-editor");
            await browser.ReportAsync("saving");
            await Until(() => head.SaveText.StartsWith(isGerman ? "Wird" : "Saving", StringComparison.Ordinal));
            Press(head, isGerman ? "Rückgängig (Strg+Z)" : "Undo (Ctrl+Z)");
            Press(head, isGerman ? "Exportieren" : "Export");
            await Until(() => browser.Pressed.SequenceEqual(["undo", "download"]));
            var file = head.GetVisualDescendants().OfType<Button>().Single(button => button.Flyout is MatFreshMenu);
            var entries = await HasMenu(head, 3);
            // The page speaks the language of the program and names its entries.
            Assert.Contains("window.DtHost", await browser.TextAsync("/app/desktop.js"));
            Assert.Contains($"language = '{(isGerman ? "de" : "en")}'", await browser.TextAsync("/app/desktop.js"));
            Assert.Equal(["Neues Design …", "Größe ändern …", "Etwas Neues"], entries.OfType<MenuItem>().Select(item => item.Header));
            await browser.PostAsync("/app/touch");
            await Until(() => !file.Flyout!.IsOpen);
            ((MenuItem)entries[3]).RaiseEvent(new(MenuItem.ClickEvent));
            await Until(() => browser.Pressed.LastOrDefault() == "file:stars");
            // An older server has only German and no names: the program has its own words for what it knows.
            browser.IsOldPage = true;
            await browser.ReportAsync("dirty");
            await Until(() => head.State!.File[0]!.Id is null);
            entries = await HasMenu(head, 3);
            Assert.Equal(isGerman ? ["Neues Design …", "Größe ändern …", "Etwas Neues"] : ["New design …", "Change size …", "Etwas Neues"], entries.OfType<MenuItem>().Select(item => item.Header));
            ((MenuItem)entries[3]).RaiseEvent(new(MenuItem.ClickEvent));
            await Until(() => browser.Pressed.LastOrDefault() == "file:3");
            browser.IsOldPage = false;
            await browser.ReportAsync("readonly", "3 Personen haben Zugriff", 2, "series", "copy");
            await Until(() => Texts(window).Contains("2"));
            await Shot("3-editor-shared");
            window.Width = 860;
            await browser.ReportAsync("offline", "3 Personen haben Zugriff", 0, "series", "share");
            await Until(() => head.SaveText == (isGerman ? "Keine Verbindung" : "No connection"));
            await Shot("3-editor-narrow");
            window.Width = 1240;
            Press(head, isGerman ? "Zurück" : "Back");
            await Until(() => !window.IsEditing);
            Assert.IsType<DesignsPage>(window.Current);
            await window.GoAsync(MainWindow.Place.Templates);
            Assert.True(menu is { IsEffectivelyVisible: true, IsFolded: false });
            Assert.Empty(core.Library.Designs.List());

            var templates = Assert.IsType<TemplatesPage>(window.Current);
            await Until(() => templates.Tiles.Take(6).All(tile => tile.GetVisualDescendants().OfType<Picture>().Any(picture => picture.HasPicture)));
            await Shot("4-templates");
            Assert.InRange(templates.Tiles.Count, 20, 100);
            Assert.Equal(core.Templates.Families.Select(family => family.Key), core.Templates.Gallery(new()).Families.Select(family => family.Key));
            Assert.Contains(templates.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.StartsWith($"{core.Templates.Families.Count} ", StringComparison.Ordinal) == true);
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

            // Without a connection there is a way out, after a question; asked twice, it is one question.
            browser.OnLeave = page => page.PostAsync("/app/stay", new StringContent("""{"save":"offline"}""", System.Text.Encoding.UTF8, "application/json"));
            foreach (var isSure in new[] { false, true })
            {
                var leaving = window.LeaveEditorAsync();
                Assert.Same(leaving, window.LeaveEditorAsync());
                await Until(() => window.OwnedWindows.Count == 1);
                Assert.Contains(isGerman ? "Das Design ist nicht gespeichert" : "The design is not saved", Texts(window.OwnedWindows[0]));
                Press(window.OwnedWindows[0], isSure ? isGerman ? "Trotzdem schließen" : "Close anyway" : isGerman ? "Abbrechen" : "Cancel");
                Assert.Equal((isSure, !isSure), (await leaving, window.IsEditing));
            }

            // The line to the page is gone for a moment when the network of the computer changes: it is asked to save all the same.
            browser.OnLeave = page => page.GetAsync("/app/left");
            await window.OpenAsync(design.Id);
            await Until(() => browser.IsListening);
            browser.DropLine();
            await Task.Delay(100);
            var asked = window.LeaveEditorAsync();
            Assert.False(asked.IsCompleted);
            await Until(() => asked.IsCompleted);
            Assert.True(await asked && !window.IsEditing);
            await window.OpenAsync(design.Id);
            await Until(() => browser.IsListening);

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
            await HasMenu(designs.Tiles[0], 4);
            await Until(() => Texts(window).Contains(isGerman ? "8 Designs" : "8 designs"));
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
            var settings = Assert.IsType<SettingsPage>(window.Current);
            settings.Choose(SettingsTab.Designs);
            await Shot("13-settings-designs");
            settings.Choose(SettingsTab.General);
            var theme = window.GetVisualDescendants().OfType<ComboBox>().First(box => Avalonia.Automation.AutomationProperties.GetName(box) == (isGerman ? "Erscheinungsbild" : "Appearance"));
            var before = Application.Current!.RequestedThemeVariant;
            theme.SelectedIndex = 2;
            Assert.Equal(("dark", "dark", Avalonia.Styling.ThemeVariant.Dark), (core.Settings.Read().Theme, core.Editor.Theme, Application.Current.ActualThemeVariant));
            theme.SelectedIndex = 0;
            Assert.Null(core.Editor.Theme);
            Application.Current.RequestedThemeVariant = before;
            await window.GoAsync(MainWindow.Place.Start);
            await Shot("14-start");

            // Back from a design is back to the page it was opened from, and the menu marks that one.
            await window.OpenAsync(core.Library.Designs.List()[0].Id);
            await Until(() => browser.IsListening);
            await window.LeaveEditorAsync();
            Assert.IsType<StartPage>(window.Current);
            Assert.Equal(MainWindow.Place.Start, window.ShownPlace);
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
            Assert.IsType<SettingsPage>(window.Current).Choose(SettingsTab.Connections);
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
            await HasMenu(window.GetVisualDescendants().OfType<PlaceChooser>().Single(), 3);
            await HasMenu(designs.Tiles[1], 2);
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
            await window.ShowSettingsAsync(SettingsTab.Connections);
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

    [Theory]
    [InlineData("de"), InlineData("en")]
    public async Task A_picture_dropped_on_the_start_page_begins_a_design(string language)
    {
        await using var app = new TestApp();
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
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS_THEME") == "dark") Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            Browsers.Make = () => new FakeBrowser();
            MainWindow.LeaveTime = TimeSpan.FromSeconds(5);
            using var updater = new Updater(app.Core);
            var window = new MainWindow(app.Core, updater);
            window.Show();
            await Pause();
            var hint = language == "de" ? "Neues Design mit diesem Bild" : "New design with this picture";
            var (picture, other) = (Path.Combine(app.Folder("Fotos"), "Am Meer.png"), Path.Combine(app.Folder("Fotos"), "Brief.txt"));
            Directory.CreateDirectory(app.Folder("Fotos"));
            using (var drawn = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(300, 200), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque)) drawn.Save(picture);
            await File.WriteAllTextAsync(other, "kein Bild");

            // Over the page it says what will happen, and nothing any more when the hand goes away.
            using var one = await CarryAsync(picture);
            Drag(Avalonia.Input.Raw.RawDragEventType.DragEnter, one);
            Drag(Avalonia.Input.Raw.RawDragEventType.DragOver, one);
            await Pause();
            Assert.Contains(hint, Texts(window));
            if (Shots is not null) window.CaptureRenderedFrame()!.Save(Path.Combine(Shots, $"{language}-start-drop.png"));
            Drag(Avalonia.Input.Raw.RawDragEventType.DragLeave, one);
            Assert.DoesNotContain(hint, Texts(window));

            // What is no picture, or more than one, is said on the page.
            var page = Assert.IsType<StartPage>(window.Current);
            foreach (var wrongOne in new[] { new[] { other }, [picture, other] })
            {
                using var carried = await CarryAsync(wrongOne);
                Drag(Avalonia.Input.Raw.RawDragEventType.DragOver, carried);
                Drag(Avalonia.Input.Raw.RawDragEventType.Drop, carried);
                await Until(() => !string.IsNullOrEmpty(page.Problem));
                Assert.False(window.IsEditing);
            }
            Assert.Empty(app.Core.Library.Designs.List());

            using var again = await CarryAsync(picture);
            Drag(Avalonia.Input.Raw.RawDragEventType.DragOver, again);
            Drag(Avalonia.Input.Raw.RawDragEventType.Drop, again);
            await Until(() => window.IsEditing);
            var design = Assert.Single(app.Core.Library.Designs.List());
            Assert.Equal("Am Meer", design.Name);
            var document = DocumentValidator.Parse(app.Core.Library.Designs.Read(design.Id)!.DocumentJson)!;
            Assert.Equal((300, 200, "px"), (document.Width, document.Height, document.Unit));
            window.Close();

            void Drag(Avalonia.Input.Raw.RawDragEventType what, Avalonia.Input.IDataTransfer files) => window.DragDrop(new Point(700, 400), what, files, Avalonia.Input.DragDropEffects.Copy);

            async Task<Avalonia.Input.DataTransfer> CarryAsync(params string[] files)
            {
                var carried = new Avalonia.Input.DataTransfer();
                foreach (var file in files) carried.Add(Avalonia.Input.DataTransferItem.CreateFile((await Avalonia.Platform.Storage.StorageProviderExtensions.TryGetFileFromPathAsync(window.StorageProvider, file))!));
                return carried;
            }
        }
    }

    [Fact]
    public async Task Windows_logs_off_while_a_design_is_open()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var app = new TestApp();
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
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
            Browsers.Make = () => new FakeBrowser();
            using var updater = new Updater(app.Core);
            var window = new MainWindow(app.Core, updater);
            var isClosed = false;
            window.Closed += (_, _) => isClosed = true;
            window.Show();
            await window.CreateAsync(FormatPresets.Find("business-card")!, Target.Here);
            var browser = FakeBrowser.Last!;
            await Until(() => browser.IsListening);
            var isAsked = false;
            var leave = browser.OnLeave;
            browser.OnLeave = page =>
            {
                isAsked = true;
                return leave(page);
            };
            LogOff(window);
            // At once, and the page could save before.
            Assert.True(isClosed);
            Assert.True(isAsked);
        }
    }

    /// <summary>What Avalonia does with every window when Windows logs off.</summary>
    private static void LogOff(Window window) => typeof(Window).GetMethod("CloseCore", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, [WindowCloseReason.ApplicationShutdown, false, false]);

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

    private static void Press(Control parent, string name) => parent.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == name || button.Content as string == name).RaiseEvent(new(Button.ClickEvent));

    /// <summary>Opens the menu of a button; the entries stand in it, not only in its list.</summary>
    private static async Task<IReadOnlyList<Control>> HasMenu(Control owner, int least)
    {
        var button = owner.GetSelfAndVisualDescendants().OfType<Button>().Single(item => item.Flyout is MatFreshMenu);
        var menu = (MatFreshMenu)button.Flyout!;
        menu.ShowAt(button);
        await Pause();
        Assert.True(menu.Entries.OfType<MenuItem>().Count() >= least, $"{menu.Entries.Count} entries");
        Assert.All(menu.Entries.OfType<MenuItem>(), item => Assert.True(item.Bounds is { Width: > 100, Height: > 20 }, $"{item.Header}: {item.Bounds}"));
        if (owner is not EditorBar) menu.Hide();
        return menu.Entries;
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
