using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using MatCanDesktop.Core.Editor;
using MatDesktop;

namespace MatCanDesktop.Controls;

/// <summary>What stands above the sheets of a print (docs/HOST.md in MatCan, "The view of a print"): what they are, how far they are, and what can be made of them. The page draws only the sheets.</summary>
internal sealed class PrintBar : StackPanel
{
    private readonly MatOrders _orders;
    private readonly TextBlock _meta = MatOptions.Words("", isStrong: true), _status = MatOptions.Words("");
    private readonly ProgressBar _progress = new ProgressBar { Width = 180, Maximum = 1, VerticalAlignment = VerticalAlignment.Center }.Themed("MatProgress");
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly MatInfoBar _warnings = new() { Margin = new Thickness(12, 10, 12, 0) }, _error = new() { Margin = new Thickness(12, 10, 12, 0) };
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private string _shown = "";

    public PrintBar(Func<PrintOrder, bool> tell)
    {
        _orders = new MatOrders((_, order) => tell((PrintOrder)order));
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _progress.Named(T("Fortschritt", "Progress"));
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center, Children = { _meta, _progress, _status } };
        SetColumn(_right, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { words, _right } };
        Children.Add(new Border { Height = OptionRow.RowHeight, Padding = new Thickness(18, 0, 12, 0), BorderThickness = new Thickness(0, 0, 0, 1), Child = row }.Use(Border.BorderBrushProperty, "Mat.Border").Use(Border.BackgroundProperty, "Mat.Surface"));
        Children.Add(_error);
        Children.Add(_warnings);
        Clear();
        static void SetColumn(Control control, int column) => Grid.SetColumn(control, column);
    }

    /// <summary>For tests.</summary>
    internal IReadOnlyDictionary<string, Button> Buttons => _buttons;
    internal string? Words => _meta.Text;
    internal string? Status => _status.Text;
    internal MatInfoBar Warnings => _warnings;
    internal MatInfoBar Error => _error;
    internal ProgressBar Progress => _progress;

    /// <summary>Something was pressed: the sheets get the keys.</summary>
    public event Action? Done;

    public void Clear()
    {
        IsVisible = false;
        _orders.Forget();
    }

    public void Show(EditorPrint print)
    {
        _orders.Take(print.N);
        IsVisible = true;
        (_meta.Text, _status.Text) = (print.Meta, print.Status);
        _progress.IsVisible = print.Progress is not null;
        _progress.Value = Math.Clamp(print.Progress ?? 0, 0, 1);
        Say(_error, print.Error, MatInfoSeverity.Error);
        // Set anew a message is read anew.
        var lines = string.Join('\n', (print.Warnings?.Lines ?? []).Where(line => !string.IsNullOrEmpty(line)).Select(line => "•  " + line));
        Say(_warnings, print.Warnings is null ? null : string.Join('\n', new[] { print.Warnings.Title, lines }.Where(part => !string.IsNullOrEmpty(part))), MatInfoSeverity.Warning);
        ShowButtons([.. print.Buttons?.OfType<EditorPrintButton>() ?? []]);
    }

    private static void Say(MatInfoBar bar, string? message, MatInfoSeverity severity)
    {
        if (string.IsNullOrEmpty(message)) bar.Hide();
        else if (bar.Text != message) bar.Show(message, severity);
    }

    private void ShowButtons(List<EditorPrintButton> wanted)
    {
        var mark = string.Join('|', wanted.Select(button => button.Key + "=" + button.Text + button.Main));
        if (mark != _shown)
        {
            _buttons.Clear();
            _right.Children.Clear();
            // What is meant is the last one at the right, as in a dialog.
            foreach (var item in wanted.OrderBy(button => button.Main))
            {
                var button = new Button { Content = item.Icon is { } icon && OptionParts.HasIcon(icon) ? new MatIconLabel(icon, item.Text ?? "") : item.Text }.Named(item.Text ?? "");
                if (item.Main) button.Theme = Ui.Theme("MatButton.Primary");
                button.Click += (_, _) =>
                {
                    _orders.Send("press", n => new PrintOrder(n, "press", item.Key));
                    Done?.Invoke();
                };
                _buttons[item.Key] = button;
                _right.Children.Add(button);
            }
            _shown = mark;
        }
        foreach (var item in wanted) _buttons[item.Key].IsEnabled = !item.Off;
    }
}
