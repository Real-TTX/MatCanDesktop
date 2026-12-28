using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MatCan.Core.Documents;
using MatCanDesktop.Browser;
using MatCanDesktop.Controls;
using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Editor;
using MatCanDesktop.Core.Models;
using MatCanDesktop.Core.Server;
using MatCanDesktop.Dialogs;
using MatCanDesktop.Pages;
using MatDesktop;
using Microsoft.Extensions.Logging;

namespace MatCanDesktop;

/// <summary>The menu and one page beside it, or the editor with one design.</summary>
internal sealed class MainWindow : MatWindow
{
    public enum Place { Start, Designs, Server, Templates, Brand, Settings }

    /// <summary>A NAS may be slow; a page that does not answer for so long never will.</summary>
    internal static TimeSpan LeaveTime { get; set; } = TimeSpan.FromSeconds(20);

    private readonly MatNav _nav = new() { AppName = App.ProductName, Version = App.ShortVersion, Channel = App.Channel };
    private readonly MatTitleBar _bar = new() { AppName = App.ProductName, Logo = Ui.Logo, WordMark = Ui.WordMark() };
    private readonly Dictionary<Place, MatNavItem> _items;
    /// <summary>The lists keep what was searched and how far somebody has scrolled.</summary>
    private readonly Dictionary<Place, Page> _kept = [];
    private readonly ContentControl _pageHost = new() { HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch };
    private readonly EditorView _editor;
    /// <summary>The middle of the title bar: of the pages, and of an open design.</summary>
    private readonly PlaceChooser _chooser;
    private readonly EditorBar _head = new();
    /// <summary>Below the title bar while a design is open.</summary>
    private readonly OptionRow _options;
    /// <summary>Beside it, in the place of the menu.</summary>
    private readonly SideColumn _side;
    /// <summary>What lies below the open design: its pages, the zoom.</summary>
    private readonly PageFoot _foot;
    /// <summary>What the editor asks, as windows, and the menu at the pointer.</summary>
    private readonly PageDialogs _dialogs;
    /// <summary>In the place of the options while the view of a print is open.</summary>
    private readonly PrintBar _printBar;
    private readonly PlaceWatch _places;
    private readonly PlaceLine _hereLine, _serverLine;
    private readonly EditorHost _host;
    private readonly Task _isReady;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Place _place = Place.Start;
    /// <summary>Where the open design is; <see cref="_place"/> stays with the page it was opened from.</summary>
    private Place _designPlace;
    /// <summary>The answer of the page: null when it has gone, else how its design is saved that keeps it here.</summary>
    private TaskCompletionSource<string?>? _leaving;
    private Task<bool>? _leave;
    /// <summary>What the open design comes from.</summary>
    private PageService? _service;

    public MainWindow(MatCanApp core, Updater updater)
    {
        (Core, Updater) = (core, updater);
        (Title, MinWidth, MinHeight) = (App.ProductName, 860, 560);
        var saved = core.Settings.Read();
        RestorePlacement(saved.Window is { } place ? new MatWindowPlacement(place.X, place.Y, place.Width, place.Height, Enum.TryParse<MatWindowMode>(place.Mode, out var mode) ? mode : MatWindowMode.Normal) : new MatWindowPlacement(null, null, 1240, 820), new Size(1240, 820));
        PlacementChanged += (_, now) => core.Settings.Update(settings => settings with { Window = new WindowPlace(now.X, now.Y, now.Width, now.Height, now.Mode.ToString()) });
        UseOwnTitleBar();

        _items = new()
        {
            [Place.Start] = new MatNavItem("home", T("Start", "Start")),
            [Place.Designs] = new MatNavItem("image", "Designs"),
            [Place.Server] = new MatNavItem("server", "Server"),
            [Place.Templates] = new MatNavItem("template", T("Vorlagen", "Templates")),
            [Place.Brand] = new MatNavItem("palette", T("Marke", "Brand")),
            [Place.Settings] = new MatNavItem("settings", T("Einstellungen", "Settings"))
        };
        _places = new PlaceWatch(core);
        _chooser = new PlaceChooser(PlaceMenu);
        _hereLine = new PlaceLine(() => _ = GoAsync(Place.Designs));
        _serverLine = new PlaceLine(() => { if (Core.Server is null) Show(new ConnectPage(this)); else _ = GoAsync(Place.Server); });
        _nav.Foot = new StackPanel { Spacing = 2, Margin = new Thickness(0, 10, 0, 8), Children = { _hereLine, _serverLine } };
        _places.Changed += ShowPlaces;
        _bar.Center = _chooser;
        FillMenu();
        _nav.Settings = _items[Place.Settings];
        _nav.TitleBar = _bar;
        _nav.IsFolded = saved.IsMenuFolded;
        _nav.ItemInvoked += (_, item) => _ = GoAsync(_items.First(pair => pair.Value == item).Key);
        _nav.AboutRequested += (_, _) => ShowInfo();
        _nav.UpdateRequested += (_, _) => _ = ShowSettingsAsync(SettingsTab.Updates);
        _nav.FoldChanged += (_, isFolded) =>
        {
            _hereLine.IsFolded = _serverLine.IsFolded = isFolded;
            core.Settings.Update(settings => settings with { IsMenuFolded = isFolded });
        };
        _hereLine.IsFolded = _serverLine.IsFolded = _nav.IsFolded;
        updater.Changed += () => _nav.UpdateVersion = updater.Found?.Version;

        _editor = new EditorView(Path.Combine(core.Paths.DataFolder, "browser")) { IsVisible = false };
        var content = new Panel { Children = { _pageHost, _editor } }.Use(BackgroundProperty, "Mat.Surface");
        _options = new OptionRow(order => _service?.Order(order) == true);
        _side = new SideColumn(order => _service?.Order(order) == true, _options.Pictures) { PlaceInPage = at => _editor.PointToClient(at) };
        _foot = new PageFoot(order => _service?.Order(order) == true, _options.Pictures);
        _dialogs = new PageDialogs(this, order => _service?.Order(order) == true, _options.Pictures, () => IsEditing) { Page = _editor };
        _printBar = new PrintBar(order => _service?.Order(order) == true);
        Grid.SetRow(_foot, 1);
        var design = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { content, _foot } };
        Grid.SetColumn(design, 1);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { _nav, _side, design } };
        Grid.SetRow(_options, 1);
        Grid.SetRow(_printBar, 1);
        Grid.SetRow(body, 2);
        Content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { _bar, _options, _printBar, body } };
        _head.BackAsked += () => _ = LeaveHeadAsync();
        _head.Pressed += what => ToPage(service => service.Press(what));
        _head.RenameAsked += () => _ = RenameOpenAsync();
        _head.MenuOpened += () => _service?.WatchPresses();
        _options.Done += GiveKeysBack;
        _options.Opened += () =>
        {
            _editor.GiveFocus();
            _service?.WatchPresses();
        };
        _options.Taking += order => _editor.Press(PageService.AsPress(order));
        _options.Pictures.Asked += name => _service?.AskForPicture(name);
        _side.Done += GiveKeysBack;
        _side.Opened += () =>
        {
            _editor.GiveFocus();
            _service?.WatchPresses();
        };
        _side.Taking += order => _editor.Press(PageService.AsPress(order));
        _side.Dropped += files => _ = DropAsync(files);
        _foot.Done += GiveKeysBack;
        _foot.Opened += () =>
        {
            _editor.GiveFocus();
            _service?.WatchPresses();
        };
        _dialogs.Done += GiveKeysBack;
        _dialogs.Opened += () =>
        {
            _editor.GiveFocus();
            _service?.WatchPresses();
        };
        _dialogs.Dropped += files => _service?.Drop(files);
        _printBar.Done += GiveKeysBack;
        // While somebody types in the row of options or in the column, Cmd+V is for that field.
        if (OperatingSystem.IsMacOS()) Mac.AddEditMenu(this, () => IsEditing && !(FocusManager?.GetFocusedElement() is TextBox && Mac.HasKeys(this)));

        _host = new EditorHost(this);
        _isReady = Task.Run(() => core.StartEditorAsync(_host));
        _refresh.Tick += (_, _) => { _refresh.Stop(); if (!IsEditing) RefreshPage(); };
        WatchLibrary();
        core.LibraryChanged += WatchLibrary;
        core.ServerChanged += OnServerChanged;
        ShowPlace(Place.Start);
        WatchServer();
    }

    public MatCanApp Core { get; }
    public Updater Updater { get; }
    public Page? Current => _pageHost.Content as Page;
    public bool IsEditing { get; private set; }
    /// <summary>For tests: what the menu marks.</summary>
    public Place ShownPlace => _items.Single(pair => pair.Value.IsCurrent).Key;

    /// <summary>The designs of this folder, and only while it is the chosen one, keep the page up to date.</summary>
    private void WatchLibrary()
    {
        var library = Core.Library;
        library.Designs.Changed += () => Ui.Post(() => { if (library == Core.Library) { _refresh.Stop(); _refresh.Start(); } });
        Ui.Post(() => { _kept.Clear(); _places.Count(); });
        _ = Task.Run(() =>
        {
            try { library.Designs.EmptyTrash(); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Core.LogFor<MainWindow>().LogInformation("The trash stays: {Reason}", exception.Message); }
        });
    }

    private void RefreshPage()
    {
        Current?.Refresh();
        _places.Count();
    }

    private void ShowPlaces()
    {
        _hereLine.Show(_places.Here);
        _serverLine.Show(_places.Server);
        _chooser.Show(_place == Place.Server ? _places.Server : _places.Here with { Words = T("Dieser Computer", "This computer") });
    }

    private IEnumerable<Control> PlaceMenu()
    {
        yield return Ui.MenuItem(_place != Place.Server ? "check" : "monitor", T("Dieser Computer", "This computer"), () => _ = GoAsync(Place.Designs));
        if (Core.Server is { } server) yield return Ui.MenuItem(_place == Place.Server ? "check" : "server", server.Name, () => _ = GoAsync(Place.Server));
        yield return new Separator();
        yield return Ui.MenuItem("folder", T("Ordner ändern …", "Change the folder …"), () => _ = ShowSettingsAsync(SettingsTab.Designs));
        if (Core.Server is null) yield return Ui.MenuItem("plug", T("Server verbinden …", "Connect a server …"), () => Show(new ConnectPage(this)));
        else yield return Ui.MenuItem("plug", T("Verbindungen …", "Connections …"), () => _ = ShowSettingsAsync(SettingsTab.Connections));
    }

    private Place[] Places => Core.Server is null ? [Place.Start, Place.Designs, Place.Templates, Place.Brand] : [Place.Start, Place.Designs, Place.Server, Place.Templates, Place.Brand];

    private void FillMenu()
    {
        _nav.Items.Clear();
        _nav.Items.AddRange(Places.Select(place => _items[place]));
    }

    private void OnServerChanged()
    {
        // At once where it can be: the page that is shown next is one of the new server.
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Ui.Post(OnServerChanged);
            return;
        }
        FillMenu();
        WatchServer();
    }

    /// <summary>The areas of the server, for everything that offers them; without an answer the page of the server says why.</summary>
    private void WatchServer()
    {
        _kept.Clear();
        _places.Watch();
        if (Core.Server is { } server)
        {
            server.PlacesChanged += () => Ui.Post(() => { if (server == Core.Server) PlacesChanged?.Invoke(); });
            _ = Task.Run(async () =>
            {
                try { await server.ReadPlacesAsync(); }
                catch (Exception exception) when (exception is ServerAwayException or ServerLostException or MatCan.Logic.BizException or OperationCanceledException or ObjectDisposedException) { Core.LogFor<MainWindow>().LogInformation("The server does not answer: {Reason}", exception.Message); }
            });
        }
        PlacesChanged?.Invoke();
    }

    public event Action? PlacesChanged;

    // ---------------------------------------------------------------------------------------- pages

    public async Task GoAsync(Place place)
    {
        if (await LeaveEditorAsync()) ShowPlace(place);
    }

    public async Task ShowSettingsAsync(SettingsTab tab)
    {
        if (!await LeaveEditorAsync()) return;
        ShowPlace(Place.Settings);
        ((SettingsPage)Current!).Choose(tab);
    }

    private void ShowPlace(Place place)
    {
        if (place == Place.Server && Core.Server is null) place = Place.Settings;
        _place = place;
        Show(_kept.TryGetValue(place, out var kept) ? kept : _kept[place] = place switch
        {
            Place.Designs => new DesignsPage(this),
            Place.Server => new ServerDesignsPage(this),
            Place.Templates => new TemplatesPage(this),
            Place.Brand => new BrandPage(this),
            Place.Settings => new SettingsPage(this),
            _ => new StartPage(this)
        });
    }

    /// <summary>Also a page that is not in the menu: it belongs to the entry it was opened from.</summary>
    public void Show(Page page)
    {
        if (page is DetailsPage or TrashPage) _place = Place.Designs;
        else if (page is ServerTrashPage) _place = Place.Server;
        else if (page is ConnectPage) _place = Place.Settings;
        _pageHost.Content = page;
        _nav.Select(_items[_place]);
        ShowPlaces();
        page.Refresh();
    }

    public void ShowInfo() => new MatInfoWindow(new MatInfo(App.ProductName, App.Version, App.Channel, MatState.Custom(Core.Server is { } server ? F("Verbunden mit {0}", "Connected to {0}", server.Name) : T("Auf diesem Computer", "On this computer"), "--mat-success", MatStateMark.None),
        T("MatCan Desktop gestaltet Etiketten, Karten, Plakate und mehr.", "MatCan Desktop designs labels, cards, posters and more."),
        [new MatFact(T("Designs", "Designs"), Core.Library.Folder.Root, IsMono: true), new MatFact(T("Datenordner", "Data folder"), Core.Paths.DataFolder, IsMono: true)])
        { Logo = Ui.Logo, OpenLogFolder = () => Ui.OpenExternal(Core.Paths.LogFolder) }).Show(this);

    // ---------------------------------------------------------------------------------------- the editor

    public Task CreateAsync(FormatPreset format, Target target)
    {
        var name = T("Unbenannt", "Untitled") + " – " + Names.Of(format, isTile: true);
        return BeginAsync(target, library => library.Create(format.Key, null, null, null, name), server => server.CreateAsync(format.Key, null, null, null, name, target.Space, target.Folder));
    }

    public Task CreateAsync(double width, double height, string unit, Target target)
    {
        var name = T("Unbenannt", "Untitled");
        return BeginAsync(target, library => library.Create(null, width, height, unit, name), server => server.CreateAsync(null, width, height, unit, name, target.Space, target.Folder));
    }

    /// <summary>A design that begins with a picture.</summary>
    public Task CreateWithAsync(string fileName, byte[] picture, Target target) =>
        BeginAsync(target, library => library.CreateWith(fileName, picture), async server => await server.ImportAsync(await Task.Run(() => MatCanDesktop.Core.Storage.Library.PackWith(fileName, picture)), target.Space, target.Folder));

    public Task UseTemplateAsync(long template, Target target)
    {
        var library = Core.Library;
        return BeginAsync(target, here => here.UseTemplate(template), async server =>
        {
            var (file, picture) = await Task.Run(() => (library.ExportTemplate(template), Picture.AsPng(library.Templates.PreviewOf(template))));
            return await server.ImportAsync(file, target.Space, target.Folder, picture);
        });
    }

    private async Task BeginAsync(Target target, Func<Core.Storage.Library, long> here, Func<ServerClient, Task<ServerDesign>> there)
    {
        var library = Core.Library;
        if (target.IsHere || Core.Server is not { } server) await OpenAsync(await Task.Run(() => here(library)));
        else await OpenOnServerAsync((await there(server.Client)).Id);
    }

    /// <param name="isDownload">With the window for a PDF or a picture.</param>
    public async Task OpenAsync(long design, bool isDownload = false)
    {
        if (!await LeaveEditorAsync()) return;
        await _isReady;
        await ShowDesignAsync(Place.Designs, Core.Editor, Core.Editor.AddressOf(design, isDownload));
    }

    /// <summary>The same editor with a design of the server.</summary>
    public async Task OpenOnServerAsync(long design, bool isDownload = false)
    {
        if (!await LeaveEditorAsync() || Core.Server is not { } server) return;
        // The page that was clicked stays until the server has let this computer in: it says so if not.
        var (service, address) = await Task.Run(() => server.OpenAsync(design, isDownload, _host));
        await ShowDesignAsync(Place.Server, service, address);
    }

    private async Task ShowDesignAsync(Place place, PageService service, Uri address)
    {
        (_designPlace, _service) = (place, service);
        ShowEditor(true);
        await _editor.OpenAsync(address);
    }

    private void ShowEditor(bool isShown)
    {
        if (IsEditing == isShown) return;
        IsEditing = isShown;
        _head.Show(null);
        ClearSurface();
        _printBar.Clear();
        _dialogs.Forget();
        // A window with one document has no menu (DESK-11): the title bar belongs to the design, the way back is at its left.
        _bar.Center = isShown ? _head : _chooser;
        (_nav.IsVisible, _nav.TitleBar) = (!isShown, isShown ? null : _bar);
        if (isShown) (_bar.BrandWidth, _bar.IsNameVisible) = (EditorBar.BrandWidth, true);
        else _nav.ApplyWindowWidth(ClientSize.Width);
        (_editor.IsVisible, _pageHost.IsVisible) = (isShown, !isShown);
        _nav.Select(_items[_place]);
    }

    /// <summary>What the title bar says about the open design.</summary>
    public void OnReported(EditorState state)
    {
        if (!IsEditing) return;
        _head.Show(state);
        // The view of a print has nothing of a design around it, and a design nothing of a print.
        if (state.IsDesign) _printBar.Clear();
        else ClearSurface();
    }

    private void ClearSurface()
    {
        _options.Clear();
        _side.Clear();
        _foot.Clear();
    }

    /// <summary>What can be done with what is chosen in the open design.</summary>
    public void OnDescribed(EditorOptions options)
    {
        if (!IsEditing) return;
        MatCanIcons.Load(Core);
        _options.Show(options);
    }

    public void OnDescribed(EditorSide side)
    {
        if (!IsEditing) return;
        MatCanIcons.Load(Core);
        _side.Show(side);
    }

    public void OnDescribed(EditorFoot foot)
    {
        if (!IsEditing) return;
        MatCanIcons.Load(Core);
        _foot.Show(foot);
    }

    public void OnDescribed(EditorDialogs dialogs)
    {
        if (!IsEditing) return;
        MatCanIcons.Load(Core);
        _dialogs.Show(dialogs);
    }

    public void OnDescribed(EditorPrint print)
    {
        if (!IsEditing) return;
        MatCanIcons.Load(Core);
        _printBar.Show(print);
    }

    /// <summary>Files dropped on the column go to the pictures of the design.</summary>
    private async Task DropAsync(IReadOnlyList<IStorageFile> files)
    {
        var dropped = new List<PickedFile>();
        foreach (var file in files) dropped.Add(new PickedFile(file.Name, await file.ReadAsync()));
        _service?.Drop(dropped);
    }

    public void OnPicture(string name, byte[] png, double scale, bool isMask) => _options.Pictures.Set(name, png, scale, isMask);

    public void OnPagePressed()
    {
        _head.CloseMenu();
        _options.Close();
        _side.Close();
        _foot.Close();
        _dialogs.CloseMenu();
    }

    /// <summary>The design gets the keys again, unless somebody types in the row of options, the column or the foot, or something of them is open.</summary>
    private void GiveKeysBack() => Dispatcher.UIThread.Post(() =>
    {
        if (IsEditing && IsActive && !_options.HasKeys && !_side.HasKeys && !_foot.HasKeys && !_dialogs.IsOpen) _editor.TakeFocus();
    }, DispatcherPriority.Background);

    private void ToPage(Action<PageService> tell)
    {
        if (_service is not { } service) return;
        tell(service);
        _editor.TakeFocus();
    }

    /// <summary>From the view of a print back to its design, else back to the page the design was opened from.</summary>
    private Task LeaveHeadAsync()
    {
        if (_head.State is not { IsDesign: false }) return LeaveEditorAsync();
        ToPage(service => service.Press("back"));
        return Task.CompletedTask;
    }

    private async Task RenameOpenAsync()
    {
        if (_head.State is { CanRename: true } state && await Dialog.AskNameAsync(this, T("Design umbenennen", "Rename design"), state.Name, T("Umbenennen", "Rename")) is { } name) ToPage(service => service.Rename(name));
        else _editor.TakeFocus();
    }

    /// <summary>Lets the editor save and go. False when it stays, because something could not be saved.</summary>
    public Task<bool> LeaveEditorAsync()
    {
        if (!IsEditing) return Task.FromResult(true);
        return _leave is { IsCompleted: false } ? _leave : _leave = AskToLeaveAsync();
    }

    private async Task<bool> AskToLeaveAsync()
    {
        var leaving = _leaving = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_service?.AskToLeave() != true) OnLeft(EditorExit.Left, null);
        string? stays;
        while (true)
        {
            try { stays = await leaving.Task.WaitAsync(LeaveTime); }
            // While the page asks what to do about somebody else's change, the person has all the time.
            catch (TimeoutException) when (_head.State is { Save: "conflict" }) { continue; }
            catch (TimeoutException) { stays = "silent"; }
            break;
        }
        _leaving = null;
        if (stays is null) return true;
        var title = stays switch
        {
            "silent" => T("Der Editor antwortet nicht", "The editor does not answer"),
            "offline" or "error" => T("Das Design ist nicht gespeichert", "The design is not saved"),
            _ => null
        };
        var isSure = title is not null && await Dialog.AskAsync(this, title, T("Was nicht gespeichert ist, bietet er dir beim nächsten Öffnen an.", "What is not saved it offers you the next time you open the design."), T("Trotzdem schließen", "Close anyway"), isDestructive: true);
        if (isSure) ShowEditor(false); else _nav.Select(_items[_place]);
        // It may have gone after all while the question stood there.
        return !IsEditing;
    }

    /// <summary>The page has gone, because somebody asked for it or because a link in it leads somewhere else.</summary>
    public void OnLeft(EditorExit exit, long? design)
    {
        var leaving = _leaving;
        _leaving = null;
        ShowEditor(false);
        if (exit == EditorExit.Left)
        {
            RefreshPage();
            leaving?.TrySetResult(null);
            return;
        }
        leaving?.TrySetResult(null);
        if (exit is EditorExit.Details or EditorExit.Versions && design is { } id) Show(new DetailsPage(this, id));
        else ShowPlace(exit == EditorExit.Brand ? Place.Brand : Place.Start);
    }

    /// <summary>What was open cannot be shown any more: the list it came from says why.</summary>
    public void OnLost(string message)
    {
        var leaving = _leaving;
        _leaving = null;
        ShowEditor(false);
        leaving?.TrySetResult(null);
        ShowPlace(_designPlace);
        Current?.Say(message, MatInfoSeverity.Error);
    }

    /// <summary>The window that is on top: one for files belongs to it.</summary>
    /// <summary>What the page asks: its dialogs and the menu at the pointer.</summary>
    public PageDialogs Asked => _dialogs;

    public IStorageProvider Storage => ((Window?)_dialogs.Top ?? this).StorageProvider;

    public void OnStayed(string save)
    {
        var leaving = _leaving;
        _leaving = null;
        leaving?.TrySetResult(save);
    }

    /// <summary>Asks where a file goes and writes it.</summary>
    public async Task SaveFileAsync(string name, byte[] content)
    {
        // The dialog of an export closes once its file is made; a window for files that belongs to it would go with it.
        await _dialogs.WaitAsync(TimeSpan.FromSeconds(2));
        var ending = Path.GetExtension(name);
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = name, DefaultExtension = ending.TrimStart('.'), ShowOverwritePrompt = true, FileTypeChoices = [new FilePickerFileType(ending.TrimStart('.').ToUpperInvariant()) { Patterns = ["*" + ending] }]
        });
        if (file is null) return;
        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(content);
        stream.SetLength(content.Length);
    }

    // ---------------------------------------------------------------------------------------- keys and the end

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && IsEditing && (_options.IsOpen || _side.HasKeys || _foot.HasKeys) && KeyOfOptions(e)) e.Handled = true;
        if (e.Handled || !e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.N when !IsEditing: Show(new FormatsPage(this)); break;
            case Key.F when !IsEditing && Current?.Search is { } search: search.Focus(); break;
            case Key.B when !IsEditing: _nav.IsFolded = !_nav.IsFolded; break;
            case >= Key.D1 and <= Key.D9 when Places.ElementAtOrDefault(e.Key - Key.D1) is var place && e.Key - Key.D1 < Places.Length: _ = GoAsync(place); break;
            case Key.OemComma: _ = GoAsync(Place.Settings); break;
            default: e.Handled = false; break;
        }
    }

    /// <summary>While a flyout is open or somebody goes through the column the page does not hear the keys. What one does with them all the time works on.</summary>
    private bool KeyOfOptions(KeyEventArgs e)
    {
        var isCommand = e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
        if (e.Key == Key.Escape)
        {
            if (_side.IsOpen) _side.Close();
            else if (_options.IsOpen) _options.Close();
            else if (_foot.IsOpen) _foot.Close();
            else _editor.TakeFocus();
        }
        else if (isCommand && !_options.IsTyping && !_side.IsTyping && e.Key is Key.Z or Key.Y) _service?.Press(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? "redo" : "undo");
        else return false;
        return true;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _nav.ApplyWindowWidth(e.NewSize.Width);
    }

    /// <summary>
    /// The computer logs off or shuts down: a window that stays open would refuse that for all of it. Avalonia 11.3 calls it "ApplicationShutdown" and never "OSShutdown". On a Mac "Quit" in the
    /// Dock has the same name, so there MatCan closes as always.
    /// </summary>
    internal static bool IsSessionEnd(WindowCloseReason reason) => reason == WindowCloseReason.OSShutdown || (OperatingSystem.IsWindows() && reason == WindowCloseReason.ApplicationShutdown);

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || !IsEditing) return;
        if (IsSessionEnd(e.CloseReason))
        {
            // The system waits for nobody: a moment to save, and no question.
            _host.HasLeft.Reset();
            if (_service?.AskToLeave() == true) _host.HasLeft.Wait(TimeSpan.FromSeconds(3));
            return;
        }
        e.Cancel = true;
        _ = CloseLaterAsync();
    }

    private async Task CloseLaterAsync()
    {
        if (await LeaveEditorAsync()) Close();
    }
}
