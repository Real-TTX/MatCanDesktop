using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using MatCan.Logic;
using MatCanDesktop.Core.Server;
using MatCanDesktop.Core.Storage;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>One page of the window: a title, a line for messages, the content.</summary>
internal abstract class Page : UserControl
{
    protected Page(MainWindow window, string title, string? intro = null)
    {
        (Window, Frame) = (window, new MatPage(title, intro));
        Content = Frame;
    }

    protected MainWindow Window { get; }
    protected MatPage Frame { get; }
    protected Library Library => Window.Core.Library;

    /// <summary>The page is shown, or something about the designs is different.</summary>
    public virtual void Refresh() { }

    /// <summary>The field Ctrl+F goes to.</summary>
    public virtual TextBox? Search => null;

    public string? Problem => Frame.Message.Text;

    public void Say(string message, MatInfoSeverity severity = MatInfoSeverity.Success) => Frame.Message.Show(message, severity);

    /// <summary>What has just happened, at the foot of the page, and the way back.</summary>
    protected void OfferUndo(string text, Func<Task> undo)
    {
        var line = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { Ui.Text(text, wraps: false) } };
        line.Children[0].VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        line.Children.Add(Ui.Link(T("Rückgängig", "Undo"), () =>
        {
            Frame.SetFooter(null);
            _ = undo();
        }));
        Frame.SetFooter(line);
    }

    /// <summary>Runs what a button does; what goes wrong is said on the page.</summary>
    protected async Task TryAsync(Func<Task> work)
    {
        Frame.Message.Hide();
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) { Frame.Message.Show(T("Das Internet ist gerade nicht erreichbar.", "The internet cannot be reached right now."), MatInfoSeverity.Error); }
        catch (Exception exception) when (exception is ServerAwayException or ServerLostException or BizException or NotFoundException or IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            Frame.Message.Show(exception is NotFoundException ? T("Dieses Design gibt es nicht mehr.", "This design is no longer there.") : exception.Message, MatInfoSeverity.Error);
        }
    }

    protected async Task<IReadOnlyList<(string Name, byte[] Content)>> PickAsync(string title, bool isMultiple, params string[] patterns)
    {
        var files = await Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = isMultiple, FileTypeFilter = [new FilePickerFileType(T("Passende Dateien", "Matching files")) { Patterns = patterns }] });
        var picked = new List<(string, byte[])>();
        foreach (var file in files) picked.Add((file.Name, await file.ReadAsync()));
        return picked;
    }

    /// <summary>A heading in a column whose parts are 16 apart: nearer to what it belongs to.</summary>
    protected static TextBlock Section(string text, bool isFirst = false)
    {
        var heading = MatFormFields.Section(text, isFirst);
        heading.Margin = new Thickness(0, isFirst ? 0 : 12, 0, -5);
        return heading;
    }

    /// <summary>Settings one below the other in a card; below the last one there is no line.</summary>
    protected static Border Rows(params MatSettingRow[] rows)
    {
        rows[^1].BorderThickness = new Thickness(0);
        var column = new StackPanel { Margin = new Thickness(0, -8) };
        column.Children.AddRange(rows);
        return Ui.Card(column);
    }
}
