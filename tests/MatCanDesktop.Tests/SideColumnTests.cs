using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Editor;
using MatDesktop;
using Xunit;

namespace MatCanDesktop.Tests;

/// <summary>
/// The column at the left with what the editor really says: the files in Sides are recorded from its page (tests/e2e/side.mjs --record). MATCAN_SHOTS = a folder for pictures of every area.
/// </summary>
[Collection("language")]
public sealed class SideColumnTests
{
    private sealed record Picture(string Png, double Scale, bool IsMask);
    private sealed record Kept(EditorSide Side, Dictionary<string, Picture> Pictures);

    private static string? Shots => Environment.GetEnvironmentVariable("MATCAN_SHOTS") is { Length: > 0 } folder ? Directory.CreateDirectory(folder).FullName : null;

    public static TheoryData<string> Files => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Sides"), "*.json").Select(file => Path.GetFileNameWithoutExtension(file)!).Order(StringComparer.Ordinal)];

    private static Kept Read(string name) => JsonSerializer.Deserialize<Kept>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sides", name + ".json")), JsonSerializerOptions.Web)!;

    /// <summary>A window with only the column and an empty place for the page at its right, and a page that says what it has been told to say.</summary>
    private sealed class Stage
    {
        public Stage(string file, TestApp app)
        {
            App.UseLanguage(file[..2]);
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS_THEME") == "dark") Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            MatCanIcons.Load(app.Core);
            Kept = Read(file);
            var pictures = new MatPictures();
            pictures.Asked += name => { if (Kept.Pictures.TryGetValue(name, out var made)) Avalonia.Threading.Dispatcher.UIThread.Post(() => pictures.Set(name, Convert.FromBase64String(made.Png), made.Scale, made.IsMask)); };
            Column = new SideColumn(order =>
            {
                // As it goes to the page and is read there.
                Orders.Add(JsonDocument.Parse(JsonSerializer.Serialize(order, JsonSerializerOptions.Web)).RootElement);
                return true;
            }, pictures);
            Column.Done += () => Done++;
            Column.Opened += () => Opened++;
            Page = new Border { Focusable = true };
            Grid.SetColumn(Page, 1);
            Column.PlaceInPage = at => Page.PointToClient(at);
            Window = new Window { Width = 1240, Height = 760, Content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { Column, Page } } }.Use(TemplatedControl.BackgroundProperty, "Mat.Bg");
            Window.Show();
            Say(Kept.Side);
        }

        public Kept Kept { get; }
        public SideColumn Column { get; }
        public Border Page { get; }
        public Window Window { get; }
        public List<JsonElement> Orders { get; } = [];
        public int Done { get; private set; }
        public int Opened { get; private set; }
        public JsonElement Last => Orders[^1];
        public string? Told(string name) => Last.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        /// <summary>The page says this, after everything it has been told.</summary>
        public void Say(EditorSide side)
        {
            Column.Show(side with { N = Orders.Count });
            Settle();
        }

        /// <summary>The page answers: nothing is new.</summary>
        public void Answer() => Say(new EditorSide(0, Same: true, null, null, false, null));

        public void Settle()
        {
            for (var round = 0; round < 4; round++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }

        public T Named<T>(string name) where T : Control => Column.GetVisualDescendants().OfType<T>().First(node => node.IsEffectivelyVisible && AutomationProperties.GetName(node) == name);
        public IReadOnlyList<TileGrid> Grids => [.. Column.GetVisualDescendants().OfType<TileGrid>().Where(grid => grid.IsEffectivelyVisible)];
        public SideTile Tile(int grid, int at) => Grids[grid].Made.Single(tile => tile.Item.Key == Grids[grid].Items[at].Key);
        public Point Middle(Visual at, double y = 0.5) => at.TranslatePoint(new Point(at.Bounds.Width / 2, at.Bounds.Height * y), TopLevel.GetTopLevel(at)!)!.Value;

        public void Press(Visual at, double y = 0.5)
        {
            var (top, place) = (TopLevel.GetTopLevel(at)!, Middle(at, y));
            top.MouseDown(place, MouseButton.Left);
            top.MouseUp(place, MouseButton.Left);
            Settle();
        }

        public EditorBlock Block(string kind) => Kept.Side.Panel!.Blocks!.First(block => block!.Kind == kind)!;
        public EditorSide With(string key, Func<EditorBlock, EditorBlock> change) => Kept.Side with { Panel = Kept.Side.Panel! with { Blocks = [.. Kept.Side.Panel.Blocks!.Select(block => block!.Key == key ? change(block) : block)] } };

        public void Shot(string name)
        {
            Settle();
            if (Shots is null) return;
            using var frame = Window.CaptureRenderedFrame();
            frame!.Save(Path.Combine(Shots, name + ".png"));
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
                stage.Window.Close();
            }
            catch (Exception exception) { wrong = exception; }
            return true;
        }, CancellationToken.None);
        if (wrong is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(wrong);
    }

    [Theory, MemberData(nameof(Files))]
    public Task Every_area_is_drawn_as_the_page_describes_it(string file) => Run(file, stage =>
    {
        var (column, side) = (stage.Column, stage.Kept.Side);
        Assert.True(column.IsVisible);
        Assert.Equal(SideColumn.AreasWidth + SideColumn.ColumnWidth, column.Bounds.Width);
        stage.Window.Height = 1000;
        stage.Shot(file);
        // The areas, and which one is open.
        foreach (var area in side.Areas!.OfType<EditorArea>().Where(area => !area.Hidden))
        {
            var button = stage.Named<ToggleButton>(string.IsNullOrEmpty(area.Badge) ? area.Label! : $"{area.Label}, {area.Badge}");
            Assert.Equal(area.Id == side.Current, button.IsChecked);
            Assert.True(button.Bounds is { Width: > 70, Height: 62 });
        }
        if (side.Panel!.Form is { } form)
        {
            Assert.Equal(form.Fields!.Count, column.Form!.Form.Fields.Count);
            Assert.All(form.Fields!, field => Assert.True(field!.IsWhole, $"{field.Kind} {field.Key}"));
            Assert.True(column.Form.Bounds.Width <= 308, $"{column.Form.Bounds.Width}");
        }
        else
        {
            var blocks = side.Panel.Blocks!.OfType<EditorBlock>().ToList();
            // Everything the page described has been understood.
            Assert.Equal(blocks.Count, SideParts.Rows(blocks).Sum(block => block.Pairs?.Count ?? 1));
            Assert.Equal(blocks.Count(block => block.Kind == "tiles"), stage.Grids.Count);
        }
        // Nothing sticks out of the column, and nothing lies over what follows.
        var body = column.GetVisualDescendants().OfType<StackPanel>().Single(panel => panel.Margin.Bottom == 32);
        var bottom = 0.0;
        foreach (var node in body.Children)
        {
            Assert.True(node.Bounds.Left >= 0 && node.Bounds.Right <= body.Bounds.Width + 0.5 && node.Bounds.Top >= bottom - 0.5 && node.Bounds.Height > 0, $"{node.GetType().Name} {node.Bounds}");
            bottom = node.Bounds.Bottom;
        }
        // What is far below is not there yet.
        foreach (var grid in stage.Grids) Assert.True(grid.Made.Count() <= grid.Items.Count && (grid.Items.Count < 60 || grid.Made.Count() < grid.Items.Count));
        var scroll = body.FindAncestorOfType<ScrollViewer>()!;
        scroll.Offset = new Vector(0, 1e6);
        stage.Settle();
        stage.Shot(file + "-end");
        // The page is told of nothing but that its end came into view.
        Assert.All(stage.Orders, order => Assert.Equal("more", order.GetProperty("do").GetString()));
        Assert.True(stage.Orders.Count <= 1);
    });

    [Fact]
    public Task A_press_and_a_turn_are_orders() => Run("de-templates", stage =>
    {
        stage.Press(stage.Tile(0, 1), 0.2);
        Assert.Equal(("press", stage.Block("tiles").Key, stage.Grids[0].Items[1].Key), (stage.Told("do"), stage.Told("key"), stage.Told("item")));
        var done = stage.Done;
        stage.Answer();
        Assert.True(stage.Done > done && !stage.Column.HasKeys, "the keys go back to the design");

        // The second dot of a template with variants.
        var at = stage.Grids[0].Items.ToList().FindIndex(item => item.Variants is { Count: > 2 });
        var tile = stage.Tile(0, at);
        var place = tile.TranslatePoint(new Point(26, tile.Bounds.Height - 10), stage.Window)!.Value;
        stage.Window.MouseDown(place, MouseButton.Left);
        stage.Window.MouseUp(place, MouseButton.Left);
        Assert.Equal(("turn", tile.Item.Key, tile.Item.Variants![1]!.Key), (stage.Told("do"), stage.Told("item"), stage.Told("part")));
        // The page answers with the other picture: the same tile shows it.
        var turned = tile.Item with { Current = 1, Picture = tile.Item.Variants[1]!.Picture };
        stage.Say(stage.With(stage.Block("tiles").Key, block => block with { Items = [.. block.Items!.Select(item => item!.Key == turned.Key ? turned : item)] }));
        Assert.Same(tile, stage.Tile(0, at));
        Assert.Equal(1, tile.Item.Current);

        // A filter, an area, and both ways to close.
        var list = stage.Column.GetVisualDescendants().OfType<MatChoiceBox>().First();
        list.SelectedIndex = 2;
        Assert.Equal(("fill", stage.Block("list").Key), (stage.Told("do"), stage.Told("key")));
        stage.Answer();
        stage.Press(stage.Named<ToggleButton>("Text"));
        Assert.Equal(("area", "text"), (stage.Told("do"), stage.Told("id")));
        stage.Say(stage.Kept.Side);
        Assert.False(stage.Named<ToggleButton>("Text").IsChecked);
        stage.Press(stage.Named<Button>("Bereich schließen"));
        Assert.Equal("close", stage.Told("do"));
        stage.Say(stage.Kept.Side with { Current = null, Panel = null });
        Assert.Equal(SideColumn.AreasWidth, stage.Column.Bounds.Width);
        // What stays a page stands where the column was.
        stage.Say(stage.Kept.Side with { Current = "layers", Panel = new EditorPanel("layers", "Ebenen", false, IsPage: true, null, null, null) });
        Assert.Equal(SideColumn.AreasWidth, stage.Column.Bounds.Width);
    });

    [Fact]
    public Task A_tile_is_dragged_out_of_the_window_over_the_page() => Run("de-elements", stage =>
    {
        var tile = stage.Grids[1].Made.First();
        var from = stage.Middle(tile);
        string Phase() => stage.Told("do") + " " + stage.Told("phase");
        stage.Window.MouseDown(from, MouseButton.Left);
        stage.Window.MouseMove(from + new Vector(4, 0));
        Assert.Empty(stage.Orders);
        stage.Window.MouseMove(from + new Vector(20, 0));
        Assert.Equal("start", stage.Orders[0].GetProperty("phase").GetString());
        Assert.True(stage.Column.IsCarrying);
        stage.Shot("de-drag");
        // On the way only the last place counts, and only when the page has answered.
        for (var x = 40; x <= 600; x += 40) stage.Window.MouseMove(from + new Vector(x, 100));
        Assert.True(stage.Orders.Count <= 2);
        stage.Answer();
        stage.Answer();
        Assert.Equal("drag move", Phase());
        Assert.Equal(from.X + 600 - 424, stage.Last.GetProperty("x").GetDouble(), 1.0);
        Assert.Equal(from.Y + 100, stage.Last.GetProperty("y").GetDouble(), 1.0);
        stage.Window.MouseUp(from + new Vector(600, 100), MouseButton.Left);
        stage.Settle();
        Assert.Equal(("drag end", tile.Item.Key), (Phase(), stage.Told("item")));
        Assert.False(stage.Column.IsCarrying);
        Assert.DoesNotContain(stage.Orders, order => order.GetProperty("do").GetString() == "press");
        var done = stage.Done;
        stage.Answer();
        Assert.True(stage.Done > done);

        // Escape lets it go; the button that is still down does nothing any more.
        tile.Focus();
        stage.Window.MouseDown(from, MouseButton.Left);
        stage.Window.MouseMove(from + new Vector(200, 0));
        stage.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(stage.Column.IsCarrying);
        stage.Answer();
        stage.Window.MouseUp(from + new Vector(200, 0), MouseButton.Left);
        stage.Settle();
        Assert.Equal("drag cancel", Phase());

        // While it hangs there the page says something new: it is the same tile that is let go in the end.
        stage.Window.MouseDown(from, MouseButton.Left);
        stage.Window.MouseMove(from + new Vector(200, 0));
        stage.Say(stage.With(stage.Kept.Side.Panel!.Blocks!.OfType<EditorBlock>().Where(block => block.Kind == "tiles").ElementAt(1).Key, block => block with { Items = [.. block.Items!.Skip(1), block.Items![0]] }));
        Assert.True(stage.Column.IsCarrying);
        stage.Window.MouseUp(from + new Vector(500, 0), MouseButton.Left);
        stage.Settle();
        Assert.Equal(("drag end", tile.Item.Key), (Phase(), stage.Told("item")));
    });

    [Fact]
    public Task The_dots_of_a_motif_open_its_colours() => Run("de-elements", stage =>
    {
        var at = stage.Grids[0].Items.ToList().FindIndex(item => item.Variants is { Count: > 1 });
        var tile = stage.Tile(0, at);
        stage.Press(tile, 1 - 10 / tile.Bounds.Height);
        Assert.Equal(1, stage.Opened);
        Assert.Empty(stage.Orders);
        var variants = stage.Column.Variants!;
        Assert.True(stage.Column.HasKeys);
        Assert.Equal(tile.Item.Variants!.Select(variant => variant!.Key), variants.Items.Select(item => item.Key));
        stage.Shot("de-variants");
        stage.Press(variants.Made.Single(made => made.Item.Key == variants.Items[1].Key), 0.3);
        Assert.Equal(("press", tile.Item.Key, variants.Items[1].Key), (stage.Told("do"), stage.Told("item"), stage.Told("part")));
        Assert.False(stage.Column.IsOpen);
        stage.Answer();
        Assert.False(stage.Column.HasKeys);

        // Dragged out of there: it is out of the way, and closes in the end.
        stage.Press(tile, 1 - 10 / tile.Bounds.Height);
        var variant = stage.Column.Variants!.Made.First();
        var (top, place) = (TopLevel.GetTopLevel(variant)!, stage.Middle(variant, 0.3));
        top.MouseDown(place, MouseButton.Left);
        top.MouseMove(place + new Vector(30, 0));
        Assert.Equal(0, variant.FindAncestorOfType<FlyoutPresenter>()!.Opacity);
        top.MouseMove(place + new Vector(500, 0));
        stage.Answer();
        stage.Answer();
        top.MouseUp(place + new Vector(500, 0), MouseButton.Left);
        stage.Settle();
        Assert.Equal(("end", tile.Item.Key, variant.Item.Key), (stage.Told("phase"), stage.Told("item"), stage.Told("part")));
        Assert.False(stage.Column.IsOpen);
    });

    [Fact]
    public Task A_search_is_right_at_every_letter_and_keeps_its_field() => Run("de-elements", stage =>
    {
        var search = stage.Column.GetVisualDescendants().OfType<MatTextField>().Single();
        stage.Press(search);
        Assert.True(stage.Column.HasKeys && stage.Column.IsTyping);
        stage.Window.KeyTextInput("K");
        Assert.Equal(("fill", "K"), (stage.Told("do"), stage.Told("value")));
        var key = stage.Told("key")!;
        stage.Window.KeyTextInput("ä");
        // The page answers with other tiles, and with what stood there one letter ago.
        stage.Column.Show(stage.With(key, block => block with { Value = JsonSerializer.SerializeToElement("K") }) with { N = 1 });
        stage.Settle();
        Assert.Equal("Kä", search.Text);
        Assert.Equal("Kä", stage.Told("value"));
        stage.Say(stage.With(key, block => block with { Value = JsonSerializer.SerializeToElement("Kä") }));
        Assert.Same(search, stage.Column.GetVisualDescendants().OfType<MatTextField>().Single());
        Assert.True(search.IsFocused);
        // Escape empties it, the second one gives the keys back.
        stage.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal("", stage.Told("value"));
        stage.Say(stage.Kept.Side);
        var done = stage.Done;
        stage.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        stage.Settle();
        Assert.True(!stage.Column.HasKeys && stage.Done > done);
        // A press on a tile takes them out of the field, too.
        stage.Press(search);
        stage.Press(stage.Grids[1].Made.First());
        stage.Answer();
        Assert.False(stage.Column.HasKeys);
    });

    [Fact]
    public Task With_the_keys_one_goes_from_tile_to_tile() => Run("de-icons", stage =>
    {
        var grid = stage.Grids[0];
        stage.Tile(0, 0).Focus(NavigationMethod.Tab);
        stage.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Assert.True(stage.Tile(0, 1).IsFocused);
        stage.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Assert.True(stage.Tile(0, 6).IsFocused);
        stage.Shot("de-keys");
        // The last one was not there: it is made, and comes into view.
        stage.Window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        stage.Settle();
        var last = stage.Tile(0, grid.Items.Count - 1);
        Assert.True(last.IsFocused && stage.Middle(last).Y < stage.Window.Height);
        stage.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(("press", last.Item.Key), (stage.Told("do"), stage.Told("item")));
        stage.Answer();
        // Whoever works with the keys stays where they are.
        Assert.True(last.IsFocused && stage.Column.HasKeys);
        // The next Tab leaves the tiles.
        stage.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Assert.False(stage.Window.FocusManager!.GetFocusedElement() is SideTile);
    });

    [Fact]
    public Task More_is_asked_for_at_the_end_and_only_once() => Run("de-motifs", stage =>
    {
        var scroll = stage.Grids[0].FindAncestorOfType<ScrollViewer>()!;
        var before = stage.Orders.Count;
        for (var round = 0; round < 3; round++)
        {
            scroll.Offset = new Vector(0, 1e6 + round);
            stage.Settle();
        }
        Assert.Equal(Math.Max(1, before), stage.Orders.Count);
        Assert.Equal("more", stage.Told("do"));
        var tiles = stage.Block("tiles");
        stage.Say(stage.With(tiles.Key, block => block with { Items = [.. block.Items!, .. block.Items!.Select(item => item! with { Key = item.Key + "b" })], More = false }));
        Assert.Equal(tiles.Items!.Count * 2, stage.Grids[0].Items.Count);
        // It goes on where it was.
        Assert.True(scroll.Offset.Y > 0);
        // Another place begins at the top.
        stage.Say(stage.Kept.Side with { Panel = stage.Kept.Side.Panel! with { Place = "elsewhere" } });
        Assert.Equal(0, scroll.Offset.Y);
    });

    [Fact]
    public Task Two_thousand_tiles_are_a_few() => Run("de-icons", stage =>
    {
        var tiles = stage.Block("tiles");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        stage.Say(stage.With(tiles.Key, block => block with { Items = [.. Enumerable.Range(0, 2000).Select(at => block.Items![at % block.Items!.Count]! with { Key = "i" + at })] }));
        Assert.True(watch.ElapsedMilliseconds < 1500, $"{watch.ElapsedMilliseconds} ms");
        Assert.True(stage.Grids[0].Made.Count() < 160, $"{stage.Grids[0].Made.Count()}");
        var scroll = stage.Grids[0].FindAncestorOfType<ScrollViewer>()!;
        scroll.Offset = new Vector(0, scroll.Extent.Height / 2);
        stage.Settle();
        Assert.True(stage.Grids[0].Made.Count() < 160 && stage.Grids[0].Made.All(tile => int.Parse(tile.Item.Key[1..]) > 500));
    });

    [Fact]
    public Task Position_and_effects_are_filled_in_the_column() => Run("de-effects", stage =>
    {
        var form = stage.Column.Form!;
        Assert.True(stage.Named<Button>("Zurück").IsVisible);
        var tiles = form.Form.Fields.First(field => field.Kind is "tiles" or "switch" or "slider");
        form.Fill(tiles.Key, tiles.Kind == "switch" ? true : tiles.Kind == "slider" ? tiles.Max : tiles.Options![1].Value);
        Assert.Equal(("fill", "effects", tiles.Key), (stage.Told("do"), stage.Told("form"), stage.Told("key")));
        // Other fields in the same panel: the same form.
        var described = stage.Kept.Side.Panel!;
        stage.Say(stage.Kept.Side with { Panel = described with { Form = described.Form! with { Fields = [.. described.Form.Fields!, new MatField("slider", "Weich", "Weich", 0, 10)] } } });
        Assert.Same(form, stage.Column.Form);
        stage.Press(stage.Named<Button>("Zurück"));
        Assert.Equal("back", stage.Told("do"));
        stage.Say(Read("de-uploads").Side);
        Assert.Null(stage.Column.Form);
        Assert.Single(stage.Grids);
        // While the page asks something nothing here can be used.
        stage.Say(Read("de-uploads").Side with { Off = true });
        Assert.False(stage.Grids[0].IsEffectivelyEnabled);
    });
}
