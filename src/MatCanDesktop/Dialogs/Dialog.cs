using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;

namespace MatCanDesktop.Dialogs;

/// <summary>A small window with one question. The editor is a view of the system: nothing of the program can lie above it, but a window can.</summary>
internal sealed class Dialog : MatWindow
{
    private Dialog(string title, Control body, string confirm, bool isDestructive, Func<string?>? check)
    {
        (Title, Width, SizeToContent, CanResize, ShowInTaskbar) = (title, 440, SizeToContent.Height, false, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var problem = Ui.Text("");
        problem.Use(TextBlock.ForegroundProperty, "Mat.DangerText");
        problem.IsVisible = false;
        var yes = new Button { Content = confirm, IsDefault = !isDestructive, Theme = Ui.Theme(isDestructive ? "MatButton.Danger" : "MatButton.Primary") };
        // Enter and Escape both leave everything as it is when the question is about losing something.
        var no = new Button { Content = T("Abbrechen", "Cancel"), IsCancel = true, IsDefault = isDestructive };
        yes.Click += (_, _) =>
        {
            if (check?.Invoke() is { } wrong) (problem.Text, problem.IsVisible) = (wrong, true);
            else Close(true);
        };
        no.Click += (_, _) => Close(false);
        var heading = Ui.Text(title, "MatText.SectionTitle");
        Content = new StackPanel
        {
            Margin = new Thickness(24, 22), Spacing = 14,
            Children = { heading, body, problem, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { no, yes } } }
        };
    }

    public static async Task<bool> AskAsync(Window owner, string title, string message, string confirm, bool isDestructive = false) =>
        await new Dialog(title, Ui.Text(message), confirm, isDestructive, null).ShowDialog<bool?>(owner) == true;

    /// <returns>Null when it was cancelled.</returns>
    public static async Task<string?> AskNameAsync(Window owner, string title, string name, string confirm)
    {
        var field = new TextBox { Text = name, MaxLength = 120 }.Named("Name");
        var dialog = new Dialog(title, field, confirm, false, () => string.IsNullOrWhiteSpace(field.Text) ? T("Bitte gib einen Namen ein.", "Please enter a name.") : null);
        dialog.Opened += (_, _) =>
        {
            field.Focus();
            field.SelectAll();
        };
        return await dialog.ShowDialog<bool?>(owner) == true ? field.Text!.Trim() : null;
    }
}
