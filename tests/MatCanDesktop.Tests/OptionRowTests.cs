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
/// The row of options with what the editor really says: the files in Rows are recorded from its page (tests/e2e/options.mjs --record). MATCAN_SHOTS = a folder for pictures of every row and flyout.
/// </summary>
[Collection("language")]
public sealed class OptionRowTests
{
    private sealed record Picture(string Png, double Scale, bool IsMask);
    private sealed record Kept(EditorOptions Row, Dictionary<string, EditorOptions> Opened, Dictionary<string, Picture> Pictures);

    private static string? Shots => Environment.GetEnvironmentVariable("MATCAN_SHOTS") is { Length: > 0 } folder ? Directory.CreateDirectory(folder).FullName : null;

    public static TheoryData<string> Files => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Rows"), "*.json").Select(file => Path.GetFileNameWithoutExtension(file)!).Order(StringComparer.Ordinal)];

    private static Kept Read(string name) => JsonSerializer.Deserialize<Kept>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rows", name + ".json")), JsonSerializerOptions.Web)!;

    /// <summary>A window with only the row, and a page that says what it has been told to say.</summary>
    private sealed class Stage
    {
        public Stage(string file, TestApp app)
        {
            App.UseLanguage(file[..2]);
            if (Environment.GetEnvironmentVariable("MATCAN_SHOTS_THEME") == "dark") Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            MatCanIcons.Load(app.Core);
            Kept = Read(file);
            Row = new OptionRow(order =>
            {
                // As it goes to the page and is read there.
                Orders.Add(JsonDocument.Parse(JsonSerializer.Serialize(order, JsonSerializerOptions.Web)).RootElement);
                return true;
            });
            Row.Pictures.Asked += name => { if (Kept.Pictures.TryGetValue(name, out var made)) Avalonia.Threading.Dispatcher.UIThread.Post(() => Row.Pictures.Set(name, Convert.FromBase64String(made.Png), made.Scale, made.IsMask)); };
            Row.Done += () => Done++;
            Window = new Window { Width = 1240, Height = 760, Content = new DockPanel { LastChildFill = false, Children = { Docked(Row) } } }.Use(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "Mat.Bg");
            Window.Show();
            Say(Kept.Row);
        }

        public Kept Kept { get; }
        public OptionRow Row { get; }
        public Window Window { get; }
        public List<JsonElement> Orders { get; } = [];
        public int Done { get; private set; }
        public JsonElement Last => Orders[^1];

        private static OptionRow Docked(OptionRow row)
        {
            DockPanel.SetDock(row, Dock.Top);
            return row;
        }

        /// <summary>The page says this, after everything it has been told.</summary>
        public void Say(EditorOptions options)
        {
            Row.Show(options with { N = Orders.Count });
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

        public IEnumerable<EditorControl> Controls => (Kept.Row.Row ?? []).Concat(Kept.Row.Rest ?? []).OfType<EditorControl>().Where(control => !control.Hidden);
        public EditorControl Of(string key) => Controls.Single(control => control.Key == key);

        public Button Button(string name, Visual? within = null) =>
            (within ?? Row).GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);

        /// <summary>With the pointer, as a person does: also what lies under something that is open.</summary>
        public void Press(Visual at, double x = 0.5)
        {
            var top = TopLevel.GetTopLevel(at)!;
            var place = at.TranslatePoint(new Point(at.Bounds.Width * x, at.Bounds.Height / 2), top)!.Value;
            top.MouseDown(place, MouseButton.Left);
            top.MouseUp(place, MouseButton.Left);
            Settle();
        }

        public Button More => Button(T("Mehr", "More"));
        public static string T(string german, string english) => MatLanguage.IsGerman ? german : english;

        /// <summary>Presses it where it stands, on the row or in "Mehr".</summary>
        public void PressControl(string key)
        {
            var control = Of(key);
            if (Row.Away.Contains(key))
            {
                Press(More);
                Press(Button(control.Name, MorePanel));
            }
            else Press(Button(control.Name));
        }

        public Visual MorePanel => Row.OpenContent ?? throw new InvalidOperationException("Nothing is open.");

        public void Shot(string name, bool isOpen = false)
        {
            Settle();
            if (Shots is null) return;
            using var frame = Window.CaptureRenderedFrame();
            var part = new Rect(0, 0, frame!.PixelSize.Width, 60);
            if (isOpen)
            {
                var at = MorePanel.TranslatePoint(default, Window)!.Value;
                part = new Rect(Math.Max(0, at.X - 24), 0, MorePanel.Bounds.Width + 48, at.Y + MorePanel.Bounds.Height + 24).Intersect(new Rect(0, 0, frame.PixelSize.Width, frame.PixelSize.Height));
            }
            using var cut = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)part.Width, (int)part.Height));
            using (var context = cut.CreateDrawingContext()) context.DrawImage(frame, part, new Rect(part.Size));
            cut.Save(Path.Combine(Shots, name + ".png"));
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
    public Task Every_row_is_drawn_and_everything_opens_and_closes(string file) => Run(file, stage =>
    {
        var row = stage.Row;
        Assert.True(row.IsVisible);
        foreach (var width in new[] { 1600, 1240, 1000, 860 })
        {
            stage.Window.Width = width;
            stage.Settle();
            stage.Shot($"{file}-row-{width}");
            // Every control is on the row or in "Mehr", nothing is cut off and nothing covers its neighbour.
            var there = row.GetVisualDescendants().OfType<Control>().Where(node => node.IsEffectivelyVisible && node.GetVisualParent() is StackPanel { Parent: Grid { Parent: OptionRow } }).ToList();
            Assert.Equal(stage.Controls.Count(), there.Count(node => node is not Border { Width: 1 }) + row.Away.Count);
            var right = 0.0;
            foreach (var node in there)
            {
                var x = node.TranslatePoint(default, row)!.Value.X;
                Assert.True(x >= right && node.Bounds.Width > 0, $"{width}: {AutomationProperties.GetName(node)} at {x}, the one before ends at {right}");
                right = x + node.Bounds.Width;
            }
            Assert.True(right <= width - 12, $"{width}: the row ends at {right}");
            // A line stands between two groups, never at an end.
            Assert.False(there[0] is Border { Width: 1 } || there[^1] is Border { Width: 1 });
        }
        stage.Window.Width = 1240;
        stage.Settle();
        if (row.Away.Count > 0)
        {
            stage.Press(stage.More);
            Assert.True(row.IsOpen);
            stage.Shot($"{file}-more", isOpen: true);
            stage.Press(stage.More);
            Assert.False(row.IsOpen);
            Assert.Empty(stage.Orders);
        }

        foreach (var (key, answer) in stage.Kept.Opened)
        {
            stage.PressControl(key);
            Assert.Equal(("press", key), (stage.Last.GetProperty("do").GetString(), stage.Last.GetProperty("key").GetString()));
            stage.Say(answer);
            Assert.True(row.IsOpen, key);
            // Nothing has the keys by itself but the search of the fonts.
            Assert.True(stage.Window.FocusManager!.GetFocusedElement() is not TextBox text || text.FindAncestorOfType<MatPickList>() is not null, key);
            var name = $"{file}-{string.Concat(key.Where(letter => char.IsLetterOrDigit(letter)))}";
            string id;
            if (answer.Form is { } form)
            {
                id = form.Id;
                // Every field of the page is a field here, with the value of the page.
                var known = form.Fields!.OfType<MatField>().ToList();
                Assert.All(known, field => Assert.True(field.IsWhole, $"{key}: {field.Kind} {field.Key}"));
                Assert.Equal(form.Id, row.Form!.Form.Id);
                stage.Shot(name, isOpen: true);
                foreach (var slider in row.Form.GetVisualDescendants().OfType<MatValueSlider>()) Assert.True(double.IsFinite(slider.Value));
            }
            else
            {
                id = answer.Menu!.Id;
                Assert.Equal(answer.Menu.Items!.Count, row.Entries.Count);
                stage.Shot(name, isOpen: true);
            }
            // Its own button closes it, and the page hears of it once.
            var before = stage.Orders.Count;
            stage.Press(row.Away.Contains(key) ? stage.More : stage.Button(stage.Of(key).Name));
            Assert.False(row.IsOpen, key);
            Assert.Equal(before + 1, stage.Orders.Count);
            Assert.Equal(("close", id), (stage.Last.GetProperty("do").GetString(), stage.Last.GetProperty("id").GetString()));
            stage.Say(stage.Kept.Row);
            Assert.False(row.HasKeys);
        }
    });

    [Fact]
    public Task What_somebody_does_is_an_order() => Run("de-text", stage =>
    {
        var row = stage.Row;

        stage.Press(stage.Button("Fett (Strg+B)"));
        Assert.Equal(("press", "Fett"), (stage.Last.GetProperty("do").GetString(), stage.Last.GetProperty("key").GetString()));
        Assert.True(stage.Last.GetProperty("x").GetDouble() > 100 && stage.Last.GetProperty("width").GetDouble() >= 32);
        EditorOptions With(string key, Func<EditorControl, EditorControl> change) => stage.Kept.Row with { Row = [.. stage.Kept.Row.Row!.Select(control => control?.Key == key ? change(control) : control)] };
        stage.Say(With("Fett", control => control with { On = "true" }));
        var bold = Assert.IsType<ToggleButton>(stage.Button("Fett (Strg+B)"));
        Assert.True(bold.IsChecked);
        // The same button all the time: something may hang on it.
        stage.Say(With("Fett", control => control with { On = "mixed" }));
        Assert.Same(bold, stage.Button("Fett (Strg+B)"));
        Assert.False(bold.IsChecked);

        // The size: its buttons, a typed one that is right at every letter, and Enter gives the keys back.
        stage.Press(stage.Button("Schrift vergrößern"));
        Assert.Equal("more", stage.Last.GetProperty("part").GetString());
        stage.Say(stage.Kept.Row);
        var size = row.GetVisualDescendants().OfType<MatNumberField>().Single();
        size.Focus(NavigationMethod.Tab);
        Assert.True(row.HasKeys && row.IsTyping);
        stage.Window.KeyTextInput("4");
        Assert.Equal((4, true), (stage.Last.GetProperty("value").GetDouble(), stage.Last.GetProperty("moving").GetBoolean()));
        EditorOptions Large(double value) => With("Schriftgröße", control => control with { Value = JsonSerializer.SerializeToElement(value) });
        stage.Say(Large(4));
        stage.Window.KeyTextInput("8");
        stage.Say(Large(48));
        Assert.Equal("48", size.Text);
        var done = stage.Done;
        stage.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        stage.Settle();
        Assert.Equal((48, false), (stage.Last.GetProperty("value").GetDouble(), stage.Last.GetProperty("moving").GetBoolean()));
        Assert.True(!row.HasKeys && stage.Done > done);

        // What the page says about something older than the last order does not move anything back.
        stage.Say(Large(48));
        stage.Press(stage.Button("Fett (Strg+B)"));
        row.Show(Large(12) with { N = stage.Orders.Count - 1 });
        Assert.Equal("48", size.Text);
        stage.Say(With("Schriftgröße", control => control with { Value = JsonSerializer.SerializeToElement(12), Mixed = true }));
        Assert.Equal("12+", size.Text);
    });

    [Fact]
    public Task One_press_goes_from_one_flyout_to_the_next() => Run("de-text", stage =>
    {
        var row = stage.Row;
        var (first, second) = (stage.Kept.Opened["Schrift"], stage.Kept.Opened["Textfarbe"]);
        stage.PressControl("Schrift");
        stage.Say(first);
        Assert.Equal(first.Form!.Id, row.Form!.Form.Id);
        stage.PressControl("Textfarbe");
        Assert.Equal(["press", "close", "press"], stage.Orders.Select(order => order.GetProperty("do").GetString()));
        stage.Say(second);
        Assert.Equal(second.Form!.Id, row.Form!.Form.Id);

        // The page closes it: nothing goes back, only the keys.
        var (orders, done) = (stage.Orders.Count, stage.Done);
        stage.Say(stage.Kept.Row);
        Assert.False(row.IsOpen);
        Assert.Equal(orders, stage.Orders.Count);
        Assert.True(stage.Done > done);

        // A press beside the buttons and Escape only close.
        stage.PressControl("Textfarbe");
        stage.Say(second);
        stage.Press(row, 0.999);
        Assert.False(row.IsOpen);
        Assert.Equal("close", stage.Last.GetProperty("do").GetString());
    });

    [Fact]
    public Task A_form_fills_the_page_and_keeps_its_flyout_when_it_has_other_fields() => Run("de-text", stage =>
    {
        var row = stage.Row;
        var answer = stage.Kept.Opened["Effekte"];
        stage.PressControl("Effekte");
        stage.Say(answer);
        var form = row.Form!;
        var shadow = answer.Form!.Fields!.OfType<MatField>().First(field => field.Kind == "switch");
        form.Fill(shadow.Key, true);
        Assert.Equal(("fill", answer.Form.Id, shadow.Key, true), (stage.Last.GetProperty("do").GetString(), stage.Last.GetProperty("form").GetString(), stage.Last.GetProperty("key").GetString(), stage.Last.GetProperty("value").GetBoolean()));
        var more = new MatField("slider", "Weich", "Weich", 0, 10);
        stage.Say(answer with { Form = answer.Form with { Fields = [.. answer.Form.Fields!, more], Values = new Dictionary<string, JsonElement>(answer.Form.Values!) { ["Weich"] = JsonSerializer.SerializeToElement(4) } } });
        Assert.Same(form, row.Form);
        Assert.Contains(form.Form.Fields, field => field.Key == "Weich");
        form.Fill("Weich", 5.0, isMoving: true);
        form.Fill("Weich", 6.0, isMoving: true);
        // While the first is on its way the second waits; the page has the last one in the end.
        Assert.Equal(5, stage.Last.GetProperty("value").GetDouble());
        row.Show(answer with { N = stage.Orders.Count });
        Assert.Equal(6, stage.Last.GetProperty("value").GetDouble());
    });

    [Fact]
    public Task A_menu_says_what_was_chosen() => Run("de-barcode", stage =>
    {
        var (key, answer) = stage.Kept.Opened.First(pair => pair.Value.Menu is not null);
        stage.PressControl(key);
        stage.Say(answer);
        var at = answer.Menu!.Items!.ToList().FindIndex(entry => entry is { Header: false, Disabled: false, Items: null });
        ((MenuItem)stage.Row.Entries[at]).RaiseEvent(new(MenuItem.ClickEvent));
        Assert.Equal(("choose", answer.Menu.Id, at), (stage.Last.GetProperty("do").GetString(), stage.Last.GetProperty("id").GetString(), stage.Last.GetProperty("at")[0].GetInt32()));
        stage.Say(stage.Kept.Row);
        Assert.False(stage.Row.IsOpen);
        Assert.Equal("choose", stage.Last.GetProperty("do").GetString());
    });

    /// <summary>A page may be newer than the program.</summary>
    [Fact]
    public Task What_nobody_knows_yet_is_still_there() => Run("de-line", stage =>
    {
        static EditorControl New(string key, string kind, string? icon) => new(key, kind, key, key, icon, key, null, false, false, null, false, false, false);
        stage.Say(stage.Kept.Row with { Row = [New("Neu", "hologram", "star"), New("Ohne Bild", "button", "an-icon-of-2030"), .. stage.Kept.Row.Row!] });
        stage.Press(stage.Button("Neu"));
        Assert.Equal("Neu", stage.Last.GetProperty("key").GetString());
        Assert.Contains(stage.Button("Ohne Bild").GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Ohne Bild");
        stage.Say(stage.Kept.Row with { Form = new EditorForm("p1", "Neu", "Neu", 280, [new MatField("hologram", "x", "x"), new MatField("slider", "ohne Weg", "y"), null, new MatField("switch", "An", "an")], new Dictionary<string, JsonElement>(), [], null) });
        Assert.Single(stage.Row.Form!.Children);
        stage.Row.Clear();
        Assert.False(stage.Row.IsVisible || stage.Row.IsOpen);
    });
}
