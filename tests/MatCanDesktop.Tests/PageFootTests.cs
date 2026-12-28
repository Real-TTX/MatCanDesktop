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

/// <summary>The foot below the design with what the editor really says: the files in Feet are recorded from its page (tests/e2e/foot.mjs --record).</summary>
[Collection("language")]
public sealed class PageFootTests
{
    private sealed record Picture(string Png, double Scale, bool IsMask);
    private sealed record Kept(EditorFoot Foot, Dictionary<string, Picture> Pictures);

    private static Kept Read(string name) => JsonSerializer.Deserialize<Kept>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Feet", name + ".json")), JsonSerializerOptions.Web)!;

    private sealed class Stage
    {
        public Stage(string file, TestApp app)
        {
            App.UseLanguage(file[..2]);
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS_THEME") == "dark") Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            MatCanIcons.Load(app.Core);
            Kept = Read(file);
            Pictures.Asked += name =>
            {
                Asked.Add(name);
                if (Kept.Pictures.TryGetValue(name, out var made)) Avalonia.Threading.Dispatcher.UIThread.Post(() => Pictures.Set(name, Convert.FromBase64String(made.Png), made.Scale, made.IsMask));
            };
            Foot = new PageFoot(order =>
            {
                Orders.Add(JsonDocument.Parse(JsonSerializer.Serialize(order, JsonSerializerOptions.Web)).RootElement);
                return true;
            }, Pictures);
            Foot.Done += () => Done++;
            Foot.Opened += () => Opened++;
            Grid.SetRow(Foot, 1);
            Window = new Window { Width = 960, Height = 420, Content = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { new Border(), Foot } } }.Use(TemplatedControl.BackgroundProperty, "Mat.Bg");
            Window.Show();
            Say(Kept.Foot);
        }

        public MatPictures Pictures { get; } = new();
        public List<string> Asked { get; } = [];
        public Kept Kept { get; }
        public PageFoot Foot { get; }
        public Window Window { get; }
        public List<JsonElement> Orders { get; } = [];
        public int Done { get; private set; }
        public int Opened { get; private set; }
        public JsonElement Last => Orders[^1];
        public string? Told(string name) => Last.TryGetProperty(name, out var value) ? value.ToString() : null;

        public void Say(EditorFoot foot)
        {
            Foot.Show(foot with { N = Orders.Count });
            Settle();
        }

        public void Settle()
        {
            for (var round = 0; round < 4; round++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }

        public T Named<T>(string? name) where T : Control => Foot.GetVisualDescendants().OfType<T>().First(node => node.IsEffectivelyVisible && AutomationProperties.GetName(node) == name);
        public Point Middle(Visual at) => at.TranslatePoint(new Point(at.Bounds.Width / 2, at.Bounds.Height / 2), Window)!.Value;

        public void Press(Visual at, MouseButton button = MouseButton.Left)
        {
            Window.MouseDown(Middle(at), button);
            Window.MouseUp(Middle(at), button);
            Settle();
        }

        public void Shot(string name)
        {
            Settle();
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS") is not { Length: > 0 } folder) return;
            using var frame = Window.CaptureRenderedFrame();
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
                stage.Window.Close();
            }
            catch (Exception exception) { wrong = exception; }
            return true;
        }, CancellationToken.None);
        if (wrong is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(wrong);
    }

    [Theory, InlineData("de-pages"), InlineData("en-pages")]
    public Task The_foot_is_drawn_as_the_page_describes_it(string file) => Run(file, stage =>
    {
        var (foot, said) = (stage.Foot, stage.Kept.Foot);
        stage.Shot("foot-" + file);
        Assert.Equal((true, PageFoot.OpenHeight), (foot.IsVisible, foot.Bounds.Height));
        Assert.Equal(said.Pages!.Select(page => page!.Id), foot.Strip.Thumbs.Select(thumb => thumb.Page.Id));
        Assert.All(foot.Strip.Thumbs, thumb => Assert.Equal(thumb.Page.Picture, thumb.Drawn));
        Assert.Equal(3, stage.Asked.Count);
        // Every button has its words and stays inside.
        var words = said.Words!;
        foreach (var name in new[] { words.Fold, words.Smaller, words.Larger, words.Choose, words.Fit, words.Snap })
        {
            var button = stage.Named<Button>(name);
            Assert.True(button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), foot) is { } end && end.X <= foot.Bounds.Width && end.Y <= foot.Bounds.Height, name);
        }
        Assert.True(stage.Named<ToggleButton>(words.Snap).IsChecked);
        Assert.Empty(stage.Orders);
        // Little room: the count goes, then the slider. Folded the strip goes.
        stage.Window.Width = 560;
        stage.Shot("foot-narrow-" + file);
        Assert.True(foot.Slider.IsVisible);
        stage.Window.Width = 440;
        stage.Settle();
        Assert.False(foot.Slider.IsVisible);
        stage.Window.Width = 960;
        stage.Say(said with { Folded = true });
        stage.Shot("foot-folded-" + file);
        Assert.Equal(PageFoot.FoldedHeight, foot.Bounds.Height);
        Assert.False(foot.Strip.IsEffectivelyVisible);
    });

    [Fact]
    public Task Pages_are_opened_added_and_pulled() => Run("de-pages", stage =>
    {
        var (strip, pages) = (stage.Foot.Strip, stage.Kept.Foot.Pages!);
        stage.Press(strip.Thumbs[2]);
        Assert.Equal(("page", pages[2]!.Id), (stage.Told("do"), stage.Told("id")));
        stage.Say(stage.Kept.Foot with { Current = pages[2]!.Id });
        Assert.True(stage.Done > 0 && !stage.Foot.HasKeys, "the keys go back to the design");
        stage.Press(strip.Add);
        Assert.Equal("add", stage.Told("do"));

        void Pull(int from, double x, string shot = "")
        {
            var (start, end) = (stage.Middle(strip.Thumbs[from]), strip.TranslatePoint(new Point(x, 30), stage.Window)!.Value);
            stage.Window.MouseDown(start, MouseButton.Left);
            for (var step = 1; step <= 4; step++) stage.Window.MouseMove(start + (end - start) * step / 4);
            if (shot.Length > 0) stage.Shot(shot);
            stage.Window.MouseUp(end, MouseButton.Left);
            stage.Settle();
        }
        Pull(0, strip.Thumbs[2].Bounds.Right + 4, "foot-pull");
        Assert.Equal(("move", pages[0]!.Id, "2"), (stage.Told("do"), stage.Told("id"), stage.Told("to")));
        Pull(2, 2);
        Assert.Equal(("move", pages[2]!.Id, "0"), (stage.Told("do"), stage.Told("id"), stage.Told("to")));
        Pull(0, strip.Thumbs[1].Bounds.Right + 2);
        Assert.Equal((pages[0]!.Id, "1"), (stage.Told("id"), stage.Told("to")));
        var before = stage.Orders.Count;
        Pull(1, strip.Thumbs[1].Bounds.Center.X + 20);
        Assert.Equal(before, stage.Orders.Count);
        // Who may only look can open pages, but not move them.
        stage.Say(stage.Kept.Foot with { Moves = false, Add = null });
        Assert.False(strip.Add.IsVisible);
        before = stage.Orders.Count;
        Pull(0, strip.Thumbs[2].Bounds.Right + 4);
        Assert.True(stage.Orders.Count == before || stage.Told("do") == "page");
        stage.Press(strip.Thumbs[1]);
        Assert.Equal("page", stage.Told("do"));
    });

    [Fact]
    public Task The_menu_of_a_page_and_that_of_the_zoom() => Run("de-pages", stage =>
    {
        var (strip, menu) = (stage.Foot.Strip, Read("de-menu").Foot.Menu!);
        var pages = stage.Kept.Foot.Pages!;
        stage.Press(strip.Thumbs[1], MouseButton.Right);
        Assert.Equal(("menu", pages[1]!.Id), (stage.Told("do"), stage.Told("id")));
        stage.Say(stage.Kept.Foot with { Menu = menu with { Page = pages[1]!.Id } });
        Assert.True(stage.Foot.IsOpen && stage.Foot.HasKeys && stage.Opened == 1);
        stage.Shot("foot-menu");
        var entries = stage.Foot.Menu;
        Assert.Equal(menu.Items!.Count, entries.Count);
        var before = stage.Orders.Count;
        ((MenuItem)entries[0]).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(("choose", menu.Id, "[0]", before + 1), (stage.Told("do"), stage.Told("id"), stage.Told("at"), stage.Orders.Count));
        stage.Say(stage.Kept.Foot);
        Assert.False(stage.Foot.IsOpen);
        Assert.Equal(before + 1, stage.Orders.Count);

        // The dots at the page do the same; whoever closes it says so to the page.
        stage.Window.MouseMove(stage.Middle(strip.Thumbs[0]));
        stage.Settle();
        Assert.Equal(1, strip.Thumbs[0].More.Opacity);
        stage.Press(strip.Thumbs[0].More);
        Assert.Equal(("menu", pages[0]!.Id), (stage.Told("do"), stage.Told("id")));
        stage.Say(stage.Kept.Foot with { Menu = menu with { Id = "f9", Page = pages[0]!.Id } });
        Assert.True(stage.Foot.IsOpen);
        stage.Foot.Close();
        stage.Settle();
        Assert.Equal(("close", "f9"), (stage.Told("do"), stage.Told("id")));

        stage.Press(stage.Named<Button>(stage.Kept.Foot.Words!.Choose));
        Assert.Equal(("menu", ""), (stage.Told("do"), stage.Told("id")));
    });

    [Fact]
    public Task The_slider_follows_the_hand_and_the_page() => Run("de-pages", stage =>
    {
        var (slider, words, zoom) = (stage.Foot.Slider, stage.Kept.Foot.Words!, stage.Kept.Foot.Zoom!);
        var percent = stage.Named<Button>(words.Choose);
        Assert.Equal($"{zoom.Value:0} %", percent.Content);
        var start = slider.TranslatePoint(new Point(60, 15), stage.Window)!.Value;
        stage.Window.MouseDown(start, MouseButton.Left);
        Assert.Equal(("zoom", (zoom.Min + zoom.Max) / 2), (stage.Told("do"), stage.Last.GetProperty("value").GetDouble()));
        Assert.Equal($"{(zoom.Min + zoom.Max) / 2:0} %", percent.Content);
        // An answer that is older than the hand moves nothing back.
        stage.Say(stage.Kept.Foot);
        Assert.Equal(0.5, slider.Value, 2);
        stage.Window.MouseMove(start + new Vector(30, 0));
        stage.Window.MouseUp(start + new Vector(30, 0), MouseButton.Left);
        Assert.True(stage.Last.GetProperty("value").GetDouble() > (zoom.Min + zoom.Max) / 2);
        stage.Say(stage.Kept.Foot with { Zoom = zoom with { Value = 10, Fits = false } });
        Assert.Equal((0.0, "10 %"), (slider.Value, percent.Content));
        Assert.False(stage.Named<Button>(words.Smaller).IsEnabled);
        stage.Press(stage.Named<Button>(words.Larger));
        Assert.Equal(("step", "1"), (stage.Told("do"), stage.Told("by")));
        foreach (var (name, what) in new[] { (words.Fit, "fit"), (words.Snap, "snap"), (words.Fold, "fold") })
        {
            stage.Press(stage.Named<Button>(name));
            Assert.Equal(what, stage.Told("do"));
        }
        // On or off is what the page says.
        Assert.True(stage.Named<ToggleButton>(words.Snap).IsChecked);
        stage.Say(stage.Kept.Foot with { Snaps = false });
        Assert.False(stage.Named<ToggleButton>(words.Snap).IsChecked);
    });

    [Fact]
    public Task With_the_keys_one_goes_through_the_pages() => Run("de-pages", stage =>
    {
        var (strip, pages) = (stage.Foot.Strip, stage.Kept.Foot.Pages!);
        strip.Focus(NavigationMethod.Tab);
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None) { stage.Window.KeyPressQwerty(key, modifiers); stage.Settle(); }
        stage.Shot("foot-keys");
        Press(PhysicalKey.ArrowRight);
        Assert.Equal(("page", pages[2]!.Id), (stage.Told("do"), stage.Told("id")));
        stage.Say(stage.Kept.Foot with { Current = pages[2]!.Id });
        Assert.True(stage.Foot.HasKeys, "whoever works with the keys stays");
        var before = stage.Orders.Count;
        Press(PhysicalKey.ArrowRight);
        Assert.Equal(before, stage.Orders.Count);
        Press(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        Assert.Equal(("move", pages[2]!.Id, "1"), (stage.Told("do"), stage.Told("id"), stage.Told("to")));
        Press(PhysicalKey.Home);
        Assert.Equal(("page", pages[0]!.Id), (stage.Told("do"), stage.Told("id")));
        Press(PhysicalKey.F10, RawInputModifiers.Shift);
        Assert.Equal("menu", stage.Told("do"));
    });

    [Fact]
    public Task A_page_keeps_its_old_picture_until_the_new_one_is_there() => Run("de-pages", stage =>
    {
        var (strip, foot) = (stage.Foot.Strip, stage.Kept.Foot);
        var (thumb, old) = (strip.Thumbs[1], strip.Thumbs[1].Page.Picture!);
        EditorFoot With(string name) => foot with { Pages = [foot.Pages![0], foot.Pages[1]! with { Picture = name }, foot.Pages[2]] };
        // Somebody drags something: the page is another one again and again. Only one picture is on its way.
        foreach (var name in new[] { "a", "b", "c" }) stage.Say(With(name));
        Assert.Equal((old, 4, "a"), (thumb.Drawn, stage.Asked.Count, stage.Asked[^1]));
        var png = Convert.FromBase64String(stage.Kept.Pictures[old].Png);
        stage.Pictures.Set("a", png, 2);
        stage.Settle();
        Assert.Equal(("a", "c"), (thumb.Drawn, stage.Asked[^1]));
        stage.Pictures.Set("c", png, 2);
        stage.Settle();
        Assert.Equal(("c", 5), (thumb.Drawn, stage.Asked.Count));
        // Fifty pages: those that are not in view need none.
        stage.Say(foot with { Pages = [.. Enumerable.Range(0, 50).Select(at => new EditorPage("p" + at, "" + (at + 1), "Seite", "page:" + at))], Current = "p0" });
        Assert.InRange(stage.Asked.Count, 8, 25);
        stage.Shot("foot-many");
        // Another one is open: it comes into view.
        stage.Say(foot with { Pages = [.. Enumerable.Range(0, 50).Select(at => new EditorPage("p" + at, "" + (at + 1), "Seite", "page:" + at))], Current = "p40" });
        var at = stage.Middle(strip.Thumbs[40]).X;
        Assert.InRange(at, 0, stage.Window.Width);
        stage.Foot.Clear();
        Assert.False(stage.Foot.IsVisible);
        Assert.Empty(strip.Thumbs);
    });
}
