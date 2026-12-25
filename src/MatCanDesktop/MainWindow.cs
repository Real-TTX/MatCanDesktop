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

    private const double BarHeight = MatTitleBar.DefaultHeight, BarHeightOfEditor = 46;
    /// <summary>A NAS may be slow; a page that does not answer for so long never will.</summary>
    internal static TimeSpan LeaveTime { get; set; } = TimeSpan.FromSeconds(20);

    private readonly MatNav _nav = new() { AppName = App.ProductName, Version = App.ShortVersion, Channel = App.Channel };
    private readonly MatTitleBar _bar = new() { AppName = App.ProductName, Logo = Ui.Logo, WordMark = Ui.WordMark() };
    private readonly Dictionary<Place, MatNavItem> _items;
    /// <summary>The lists keep what was searched and how far somebody has scrolled.</summary>
    private readonly Dictionary<Place, Page> _kept = [];
    private readonly ContentControl _pageHost = new() { HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch };
    private readonly EditorView _editor;
    private readonly EditorHost _host;
    private readonly Task _isReady;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Place _place = Place.Start;
    private TaskCompletionSource<bool>? _leaving;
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
        FillMenu();
        _nav.Settings = _items[Place.Settings];
        _nav.TitleBar = _bar;
        _nav.IsFolded = saved.IsMenuFolded;
        _nav.ItemInvoked += (_, item) => _ = GoAsync(_items.First(pair => pair.Value == item).Key);
        _nav.AboutRequested += (_, _) => ShowInfo();
        _nav.UpdateRequested += (_, _) => _ = GoAsync(Place.Settings);
        _nav.FoldChanged += (_, isFolded) => { if (!IsEditing) core.Settings.Update(settings => settings with { IsMenuFolded = isFolded }); };
        updater.Changed += () => _nav.UpdateVersion = updater.Found?.Version;

        _editor = new EditorView(Path.Combine(core.Paths.DataFolder, "browser")) { IsVisible = false };
        var content = new Panel { Children = { _pageHost, _editor } }.Use(BackgroundProperty, "Mat.Surface");
        Grid.SetColumn(content, 1);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { _nav, content } };
        Grid.SetRow(body, 1);
        Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { _bar, body } };
        if (OperatingSystem.IsMacOS()) Mac.AddEditMenu(this, () => IsEditing);

        _host = new EditorHost(this);
        _isReady = Task.Run(() => core.StartEditorAsync(_host));
        _refresh.Tick += (_, _) => { _refresh.Stop(); if (!IsEditing) Current?.Refresh(); };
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

    /// <summary>The designs of this folder, and only while it is the chosen one, keep the page up to date.</summary>
    private void WatchLibrary()
    {
        var library = Core.Library;
        library.Designs.Changed += () => Ui.Post(() => { if (library == Core.Library) { _refresh.Stop(); _refresh.Start(); } });
        Ui.Post(_kept.Clear);
        _ = Task.Run(() =>
        {
            try { library.Designs.EmptyTrash(); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Core.LogFor<MainWindow>().LogInformation("The trash stays: {Reason}", exception.Message); }
        });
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
        (_place, _service) = (place, service);
        ShowEditor(true);
        await _editor.OpenAsync(address);
    }

    private void ShowEditor(bool isShown)
    {
        if (IsEditing == isShown) return;
        // The menu folds for the editor; what somebody has chosen for the pages stays.
        IsEditing = true;
        _nav.IsFolded = isShown || Core.Settings.Read().IsMenuFolded;
        IsEditing = isShown;
        _bar.Height = isShown ? BarHeightOfEditor : BarHeight;
        UseOwnTitleBar(_bar.Height);
        (_editor.IsVisible, _pageHost.IsVisible) = (isShown, !isShown);
        _nav.Select(_items[_place]);
    }

    /// <summary>Lets the editor save and go. False when it stays, because something could not be saved.</summary>
    public async Task<bool> LeaveEditorAsync()
    {
        if (!IsEditing) return true;
        if (_leaving is null)
        {
            _leaving = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_service?.AskToLeave() != true) OnLeft(EditorExit.Left, null);
        }
        if (_leaving is not { } leaving) return true;
        try { return await leaving.Task.WaitAsync(LeaveTime); }
        catch (TimeoutException)
        {
            _leaving = null;
            var isSure = await Dialog.AskAsync(this, T("Der Editor antwortet nicht", "The editor does not answer"), T("Was nicht gespeichert ist, bietet er dir beim nächsten Öffnen an.", "What is not saved it offers you the next time you open the design."), T("Trotzdem schließen", "Close anyway"), isDestructive: true);
            if (isSure) ShowEditor(false); else _nav.Select(_items[_place]);
            return isSure;
        }
    }

    /// <summary>The page has gone, because somebody asked for it or because a link in it leads somewhere else.</summary>
    public void OnLeft(EditorExit exit, long? design)
    {
        var leaving = _leaving;
        _leaving = null;
        ShowEditor(false);
        if (exit == EditorExit.Left)
        {
            Current?.Refresh();
            leaving?.TrySetResult(true);
            return;
        }
        leaving?.TrySetResult(true);
        if (exit is EditorExit.Details or EditorExit.Versions && design is { } id) Show(new DetailsPage(this, id));
        else ShowPlace(exit == EditorExit.Brand ? Place.Brand : Place.Start);
    }

    /// <summary>What was open cannot be shown any more: the list it came from says why.</summary>
    public void OnLost(string message)
    {
        var leaving = _leaving;
        _leaving = null;
        ShowEditor(false);
        leaving?.TrySetResult(true);
        ShowPlace(_place);
        Current?.Say(message, MatInfoSeverity.Error);
    }

    public void OnStayed()
    {
        _nav.Select(_items[_place]);
        var leaving = _leaving;
        _leaving = null;
        leaving?.TrySetResult(false);
    }

    /// <summary>Asks where a file goes and writes it.</summary>
    public async Task SaveFileAsync(string name, byte[] content)
    {
        var ending = Path.GetExtension(name);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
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

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _nav.ApplyWindowWidth(e.NewSize.Width);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || !IsEditing) return;
        if (e.CloseReason == WindowCloseReason.OSShutdown)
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
