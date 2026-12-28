using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Editor;
using MatCanDesktop.Dialogs;
using MatDesktop;
using Xunit;

namespace MatCanDesktop.Tests;

/// <summary>What the editor asks, as windows, with what it really says: the files in Dialogs are recorded from its page (tests/e2e/dialogs.mjs --record).</summary>
[Collection("language")]
public sealed class PageDialogTests
{
    private sealed record Picture(string Png, double Scale, bool IsMask);
    private sealed record Kept(EditorDialogs? Dialogs, EditorPrint? Print, Dictionary<string, Picture> Pictures);

    private static Kept Read(string name) => JsonSerializer.Deserialize<Kept>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Dialogs", name + ".json")), JsonSerializerOptions.Web)!;

    private sealed class Stage
    {
        private readonly Border _page = new();

        public Stage(string file, TestApp app)
        {
            App.UseLanguage(file[..2]);
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS_THEME") == "dark") Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            MatCanIcons.Load(app.Core);
            Kept = Read(file);
            Pictures.Asked += name =>
            {
                if (Kept.Pictures.TryGetValue(name, out var made)) Avalonia.Threading.Dispatcher.UIThread.Post(() => Pictures.Set(name, Convert.FromBase64String(made.Png), made.Scale, made.IsMask));
            };
            bool Tell(object order)
            {
                Orders.Add(JsonDocument.Parse(JsonSerializer.Serialize(order, order.GetType(), JsonSerializerOptions.Web)).RootElement);
                return true;
            }
            Bar = new PrintBar(Tell);
            Window = new Window { Width = 1100, Height = 700, Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { Bar, _page } } }.Use(TemplatedControl.BackgroundProperty, "Mat.Surface");
            Grid.SetRow(_page, 1);
            Dialogs = new PageDialogs(Window, Tell, Pictures, () => true) { Page = _page };
            Dialogs.Done += () => Done++;
            Window.Show();
            if (Kept.Dialogs is not null) Say(Kept.Dialogs);
            if (Kept.Print is not null) Say(Kept.Print);
        }

        public MatPictures Pictures { get; } = new();
        public Kept Kept { get; }
        public PrintBar Bar { get; }
        public PageDialogs Dialogs { get; }
        public Window Window { get; }
        public List<JsonElement> Orders { get; } = [];
        public int Done { get; private set; }
        public JsonElement Last => Orders[^1];
        public string? Told(string name) => Last.TryGetProperty(name, out var value) ? value.ToString() : null;
        public PageDialog Top => Dialogs.Top!;
        public EditorDialog Said => Kept.Dialogs!.Dialogs![^1]!;

        public void Say(EditorDialogs dialogs)
        {
            Dialogs.Show(dialogs with { N = Orders.Count });
            Settle();
        }

        public void Say(EditorPrint print)
        {
            Bar.Show(print with { N = Orders.Count });
            Settle();
        }

        /// <summary>The page has heard it and nothing is open there any more.</summary>
        public void Nothing() => Say(new EditorDialogs(0, false, [], null));

        public void Settle()
        {
            for (var round = 0; round < 4; round++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }

        public void Press(Visual at, Window window)
        {
            var middle = at.TranslatePoint(new Point(at.Bounds.Width / 2, at.Bounds.Height / 2), window)!.Value;
            window.MouseDown(middle, MouseButton.Left);
            window.MouseUp(middle, MouseButton.Left);
            Settle();
        }

        public void Shot(string name, Window? window = null)
        {
            Settle();
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS") is not { Length: > 0 } folder) return;
            using var frame = (window ?? Top).CaptureRenderedFrame();
            frame!.Save(Path.Combine(Directory.CreateDirectory(folder).FullName, name + ".png"));
        }
    }

    private static async Task Run(string file, Action<Stage> check)
    {
        await using var app = new TestApp();
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        Exception? wrong = null;
        await session.Dispatch(() =>
        {
            try
            {
                var stage = new Stage(file, app);
                check(stage);
                stage.Dialogs.Forget();
                stage.Settle();
                stage.Window.Close();
            }
            catch (Exception exception) { wrong = exception; }
            return true;
        }, CancellationToken.None);
        if (wrong is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(wrong);
    }

    [Theory, InlineData("de-new"), InlineData("de-size"), InlineData("de-problem"), InlineData("de-keys"), InlineData("de-export"), InlineData("en-export"), InlineData("de-template"), InlineData("de-danger"), InlineData("de-conflict")]
    public Task A_dialog_is_a_window_with_everything_the_page_says(string file) => Run(file, stage =>
    {
        var (dialog, said) = (stage.Top, stage.Said);
        stage.Shot("dialog-" + file);
        Assert.Equal(said.Title, dialog.Title);
        Assert.Equal(said.Problem ?? "", dialog.Problem ?? "");
        Assert.Equal(said.Buttons!.Select(button => (button!.Key, button.Text)), dialog.Buttons.Select(button => (button.Key, button.Value.Content as string)));
        // Every field is there and nothing is wider than the window.
        var hidden = said.Form!.Hidden ?? [];
        Assert.All(said.Form.Fields!, field => Assert.True(field!.IsWhole, field.Key));
        Assert.All(dialog.GetVisualDescendants().OfType<Control>().Where(node => node.IsEffectivelyVisible && node is Button or TextBox or ComboBox or ToggleButton), node =>
            Assert.True(node.TranslatePoint(new Point(node.Bounds.Width, 0), dialog) is { } end && end.X <= dialog.ClientSize.Width, AutomationProperties.GetName(node)));
        // Of the buttons the one that is meant is the last at the right.
        var places = dialog.Buttons.ToDictionary(button => button.Key, button => button.Value.TranslatePoint(default, dialog)!.Value.X);
        Assert.Equal(said.Buttons![0]!.Key, places.MaxBy(place => place.Value).Key);
        Assert.Empty(stage.Orders);
        Assert.NotNull(hidden);
    });

    [Fact]
    public Task What_is_filled_in_goes_to_the_page_and_the_window_stays_until_the_page_says_so() => Run("de-export", stage =>
    {
        var card = stage.Top.GetVisualDescendants().OfType<ToggleButton>().First(button => button.Tag as string == "svg");
        stage.Press(card, stage.Top);
        Assert.Equal(("fill", stage.Said.Id, "Dateityp", "svg"), (stage.Told("do"), stage.Told("id"), stage.Told("key"), stage.Told("value")));
        stage.Say(stage.Kept.Dialogs!);
        stage.Press(stage.Top.Buttons["go"], stage.Top);
        Assert.Equal(("press", "go"), (stage.Told("do"), stage.Told("key")));
        Assert.True(stage.Top.IsVisible);
        // Its button waits meanwhile.
        stage.Say(stage.Kept.Dialogs! with { Dialogs = [stage.Said with { Status = "Exportiert …", Buttons = [stage.Said.Buttons![0]! with { Off = true }, stage.Said.Buttons[1]] }] });
        Assert.Equal((false, "Exportiert …"), (stage.Top.Buttons["go"].IsEnabled, stage.Top.Status));
        stage.Shot("dialog-busy");
        stage.Nothing();
        Assert.Null(stage.Dialogs.Top);
        Assert.Equal(1, stage.Done);
    });

    [Fact]
    public Task Escape_says_no_once_and_a_window_that_was_closed_does_not_come_back() => Run("de-danger", stage =>
    {
        // The question is about losing something: Enter leaves everything as it is too.
        Assert.Equal((true, true, false), (stage.Top.Buttons["cancel"].IsDefault, stage.Top.Buttons["cancel"].IsCancel, stage.Top.Buttons["ok"].IsDefault));
        stage.Top.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        stage.Settle();
        Assert.Equal(("close", stage.Said.Id, 1), (stage.Told("do"), stage.Told("id"), stage.Orders.Count));
        Assert.Null(stage.Dialogs.Top);
        // What the page has said before it heard of that is old.
        stage.Dialogs.Show(stage.Kept.Dialogs! with { N = 0 });
        stage.Settle();
        Assert.Null(stage.Dialogs.Top);
        stage.Nothing();
        Assert.Single(stage.Orders);
    });

    [Fact]
    public Task A_question_lies_above_the_dialog_it_comes_from() => Run("de-export", stage =>
    {
        var first = stage.Top;
        var question = Read("de-danger").Dialogs!.Dialogs![0]!;
        stage.Say(stage.Kept.Dialogs! with { Dialogs = [stage.Said, question] });
        Assert.Equal((question.Id, first), (stage.Top.Id, stage.Top.Owner));
        stage.Say(stage.Kept.Dialogs!);
        Assert.Same(first, stage.Top);
        Assert.Equal(0, stage.Done);
        // The page is gone, and all of them with it, without an answer.
        stage.Dialogs.Forget();
        stage.Settle();
        Assert.Null(stage.Dialogs.Top);
        Assert.Empty(stage.Orders);
    });

    [Theory, InlineData("de-pictures"), InlineData("en-pictures")]
    public Task The_pictures_are_chosen_in_a_window(string file) => Run(file, stage =>
    {
        stage.Shot("dialog-" + file);
        var tiles = stage.Top.GetVisualDescendants().OfType<TileGrid>().Single();
        var said = stage.Said.Blocks!.Single(block => block!.Kind == "tiles")!;
        Assert.Equal(said.Items!.Count, tiles.Items.Count);
        Assert.InRange(tiles.Made.Count(), 10, said.Items.Count);
        Assert.IsType<MatTextField>(stage.Top.FocusManager!.GetFocusedElement());
        stage.Press(tiles.Made.First(), stage.Top);
        Assert.Equal(("press", "tiles", tiles.Made.First().Item.Key), (stage.Told("do"), stage.Told("key"), stage.Told("item")));
        // It is being fetched, one is chosen, and another tells who made it.
        var changed = said.Items.Select((item, at) => at switch
        {
            0 => item! with { Busy = true }, 1 => item! with { Chosen = true }, 2 => item! with { Links = [new EditorTileLink("author", "Foto: Annemarie von Langenberg-Hohenstein"), new EditorTileLink("provider", "Unsplash")] },
            3 => item! with { Detail = "Pexels" }, _ => item
        }).ToList();
        stage.Say(stage.Kept.Dialogs! with { Dialogs = [stage.Said with { Status = "24 von 260", Blocks = [said with { Items = changed }], Buttons = [.. stage.Said.Buttons!, new EditorDialogButton("none", "Kein Bild", Aside: true)] }] });
        stage.Shot("dialog-marks-" + file);
        Assert.Equal("Kein Bild", stage.Top.Aside.Single().Content);
        var linked = tiles.Made.First(tile => tile.Item.Links is not null);
        var at = linked.TranslatePoint(new Point(linked.Bounds.Width - 10, linked.Bounds.Height - 7), stage.Top)!.Value;
        stage.Top.MouseMove(at);
        stage.Top.MouseDown(at, MouseButton.Left);
        stage.Top.MouseUp(at, MouseButton.Left);
        stage.Settle();
        Assert.Equal(("press", "provider"), (stage.Told("do"), stage.Told("part")));
    });

    [Theory, InlineData("de-share-search"), InlineData("de-share-chosen"), InlineData("de-share-asking"), InlineData("de-share-link"), InlineData("de-credits"), InlineData("de-fonts"), InlineData("de-instruction")]
    public Task What_is_read_from_top_to_bottom_has_all_of_its_blocks(string file) => Run(file, stage =>
    {
        var (dialog, said) = (stage.Top, stage.Said);
        stage.Shot("dialog-" + file);
        Assert.Equal((true, said.Title), (said.Narrow, dialog.Title));
        Assert.All(said.Blocks!, block => Assert.True(SideParts.IsWhole(block!), block!.Kind + " " + block.Key));
        // Everybody has a row, nothing is wider than the window.
        Assert.Equal(said.Blocks!.Where(block => block!.Kind == "people").Select(block => block!.People!.Count), dialog.GetVisualDescendants().OfType<PeopleList>().Select(list => list.Rows.Count));
        Assert.All(dialog.GetVisualDescendants().OfType<Control>().Where(node => node.IsEffectivelyVisible && node is Button or TextBox or ComboBox or ToggleButton), node =>
            Assert.True(node.TranslatePoint(new Point(node.Bounds.Width, 0), dialog) is { } end && end.X <= dialog.ClientSize.Width, AutomationProperties.GetName(node)));
        // What the page says again draws nothing anew.
        var rows = dialog.GetVisualDescendants().OfType<PeopleList>().SelectMany(list => list.Rows).ToList();
        stage.Say(stage.Kept.Dialogs!);
        Assert.Equal(rows, dialog.GetVisualDescendants().OfType<PeopleList>().SelectMany(list => list.Rows));
        Assert.Empty(stage.Orders);
    });

    [Fact]
    public Task Somebody_is_found_with_the_keys_and_gets_another_permission() => Run("de-share-search", stage =>
    {
        var search = Assert.IsType<MatTextField>(stage.Top.FocusManager!.GetFocusedElement());
        Assert.True(search.IsFocused);
        stage.Top.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        stage.Settle();
        Assert.Equal(("press", "search", "enter"), (stage.Told("do"), stage.Told("key"), stage.Told("part")));
        var found = stage.Top.GetVisualDescendants().OfType<PeopleList>().First();
        stage.Press(found.Rows[1], stage.Top);
        Assert.Equal(("press", "found", stage.Said.Blocks!.Single(block => block!.Key == "found")!.People![1]!.Key), (stage.Told("do"), stage.Told("key"), stage.Told("item")));
    });

    [Fact]
    public Task A_link_is_copied_by_the_window_and_has_its_last_day() => Run("de-share-link", stage =>
    {
        var said = stage.Said.Blocks!;
        var url = said.Single(block => block!.Key == "url")!;
        var copy = stage.Top.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == url.Text);
        stage.Press(copy, stage.Top);
        Assert.Equal(url.Value.GetString(), stage.Top.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult());
        Assert.Equal(url.Done, (copy.Content as TextBlock)?.Text);
        Assert.Empty(stage.Orders);
        var day = stage.Top.GetVisualDescendants().OfType<MatDateField>().Single();
        Assert.Equal(new DateOnly(2027, 6, 30), day.Value);
        day.BringIntoView();
        stage.Settle();
        stage.Press(day, stage.Top);
        stage.Settle();
        stage.Press(day.Days.First(one => one.Tag is DateOnly { Day: 15 }), TopLevel.GetTopLevel(day.Days[0]) as Window ?? stage.Top);
        Assert.Equal(("fill", "expires", "day", "2027-06-15"), (stage.Told("do"), stage.Told("key"), stage.Told("item"), stage.Told("value")));
        var list = stage.Top.GetVisualDescendants().OfType<PeopleList>().SelectMany(people => people.GetVisualDescendants().OfType<MatChoiceBox>()).First();
        Assert.Equal(0, list.SelectedIndex & ~1);
        var other = ((ComboBoxItem)list.Items[1 - list.SelectedIndex]!).Tag as string;
        list.SelectedIndex = 1 - list.SelectedIndex;
        stage.Settle();
        Assert.Equal(("fill", "other", other), (stage.Told("do"), stage.Told("key"), stage.Told("value")));
    });

    [Theory, InlineData("de-copy"), InlineData("de-prompt")]
    public Task A_short_question_is_a_form(string file) => Run(file, stage =>
    {
        stage.Shot("dialog-" + file);
        Assert.All(stage.Said.Form!.Fields!, field => Assert.True(field!.IsWhole, field.Key));
        Assert.Equal(stage.Said.Buttons!.Select(button => button!.Key).Order(), stage.Top.Buttons.Keys.Order());
        Assert.InRange(stage.Top.ClientSize.Width, 400, 700);
    });

    [Fact]
    public Task Without_a_picture_the_window_says_so() => Run("de-nothing", stage =>
    {
        stage.Shot("dialog-nothing");
        Assert.Contains(stage.Top.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Opacity == 1 && text.Text == stage.Said.Status);
    });

    [Fact]
    public Task The_menu_opens_at_the_pointer_with_its_keys() => Run("de-menu", stage =>
    {
        var menu = stage.Kept.Dialogs!.Menu!;
        Assert.Equal(menu.Items!.Count, stage.Dialogs.Menu.Count);
        stage.Shot("dialog-menu", stage.Window);
        if (Environment.GetEnvironmentVariable("MATCAN_SHOTS") is { Length: > 0 } && stage.Dialogs.Menu[0].GetVisualRoot() is TopLevel popup) popup.CaptureRenderedFrame()?.Save(Path.Combine(Environment.GetEnvironmentVariable("MATCAN_SHOTS")!, "menu-de.png"));
        Assert.True(stage.Dialogs.IsOpen);
        var at = menu.Items.ToList().FindIndex(item => item is { Header: false, Disabled: false, Items: null });
        ((MenuItem)stage.Dialogs.Menu[at]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(("choose", menu.Id, $"[{at}]"), (stage.Told("do"), stage.Told("id"), stage.Told("at")));
        stage.Nothing();
        Assert.False(stage.Dialogs.IsOpen);
        // A press beside it closes it, and the page hears of that.
        stage.Say(stage.Kept.Dialogs with { Menu = menu with { Id = "other" } });
        stage.Dialogs.CloseMenu();
        stage.Settle();
        Assert.Equal(("close", "other"), (stage.Told("do"), stage.Told("id")));
    });

    [Theory, InlineData("de-print"), InlineData("en-print")]
    public Task Above_the_sheets_of_a_print_stands_what_they_are(string file) => Run(file, stage =>
    {
        var said = stage.Kept.Print!;
        stage.Shot("printbar-" + file, stage.Window);
        Assert.Equal((said.Meta, said.Status, false), (stage.Bar.Words, stage.Bar.Status, stage.Bar.Progress.IsVisible));
        Assert.Equal(said.Buttons!.Select(button => button!.Key).Order(), stage.Bar.Buttons.Keys.Order());
        stage.Press(stage.Bar.Buttons["pdf"], stage.Window);
        Assert.Equal(("press", "pdf"), (stage.Told("do"), stage.Told("key")));
        stage.Say(said with { State = "rendering", Progress = 0.4, Status = "12 / 30", Buttons = [.. said.Buttons!.Select(button => button! with { Off = true })], Warnings = new EditorNotes("2 Hinweise", ["Das Bild fehlt.", "Die Schrift fehlt."]) });
        stage.Shot("printbar-busy-" + file, stage.Window);
        Assert.Equal((true, 0.4, false), (stage.Bar.Progress.IsVisible, stage.Bar.Progress.Value, stage.Bar.Buttons["pdf"].IsEnabled));
        Assert.Contains("Die Schrift fehlt.", stage.Bar.Warnings.Text, StringComparison.Ordinal);
        stage.Say(said with { State = "error", Progress = null, Error = "Keine Verbindung.", Status = "" });
        Assert.Equal((true, false), (stage.Bar.Error.HasMessage, stage.Bar.Warnings.HasMessage));
        stage.Bar.Clear();
        Assert.False(stage.Bar.IsVisible);
    });
}
