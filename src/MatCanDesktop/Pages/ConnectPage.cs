using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using MatDesktop;

namespace MatCanDesktop.Pages;

/// <summary>Connects this computer to a MatCan server: the address here, the sign-in in the browser.</summary>
internal sealed class ConnectPage : Page
{
    private readonly TextBox _address = new TextBox { Watermark = "matcan.example.com", MaxLength = 300 }.Named(T("Adresse des Servers", "Address of the server"));
    private readonly Border _card = Ui.Card(new Panel());
    private CancellationTokenSource? _connecting;

    public ConnectPage(MainWindow window) : base(window, T("Server verbinden", "Connect a server"), T("Arbeite auch mit den Designs auf deinem MatCan-Server.", "Work with the designs on your MatCan server too."))
    {
        Frame.AddHeaderButton(Ui.Button("back", T("Zurück", "Back"), () => _ = Window.ShowSettingsAsync(SettingsTab.Connections)));
        _address.Text = window.Core.Server?.Name;
        _address.KeyDown += (_, e) => { if (e.Key == Key.Enter) Connect(); };
        _card.VerticalAlignment = VerticalAlignment.Top;
        Frame.Body = MatPage.FormBody(_card);
        AskForAddress();
        AttachedToVisualTree += (_, _) => Ui.Post(() => _address.Focus());
        DetachedFromVisualTree += (_, _) => _connecting?.Cancel();
    }

    public string Address { set => _address.Text = value; }

    private void AskForAddress() => _card.Child = new StackPanel
    {
        Spacing = 14,
        Children =
        {
            new MatFormField { Label = T("Adresse des Servers", "Address of the server"), Hint = T("Wie im Browser. Du meldest dich dort an und erlaubst diesen Computer.", "As in the browser. You sign in there and allow this computer."), Content = Free(_address) },
            Row(Ui.Button("plug", T("Verbinden", "Connect"), Connect, isPrimary: true))
        }
    };

    /// <summary>A control has one parent at a time.</summary>
    private static TextBox Free(TextBox field)
    {
        if (field.Parent is ContentControl before) before.Content = null;
        return field;
    }

    private static StackPanel Row(params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(buttons);
        return row;
    }

    public void Connect() => _ = TryAsync(async () =>
    {
        if (_connecting is not null) return;
        using var connecting = _connecting = new CancellationTokenSource();
        try
        {
            _card.Child = Ui.Text(T("Verbindung wird aufgebaut …", "Connecting …"), "MatText.Muted");
            if (await Window.Core.ConnectAsync(_address.Text ?? "", Ui.OpenExternal, new Progress<MatDeviceStart>(start => { if (!connecting.IsCancellationRequested) ShowCode(start); }), connecting.Token)) await Window.GoAsync(MainWindow.Place.Server);
        }
        finally
        {
            _connecting = null;
            AskForAddress();
        }
    });

    private void ShowCode(MatDeviceStart start)
    {
        var code = new SelectableTextBlock { Text = start.UserCode, FontSize = 30, FontWeight = Avalonia.Media.FontWeight.SemiBold, LetterSpacing = 3 }.Named(T("Code: ", "Code: ") + start.UserCode);
        _card.Child = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                Ui.Text(T("Erlaube es im Browser", "Allow it in the browser"), "MatText.SectionTitle"),
                Ui.Text(T("Melde dich dort an und vergleiche diesen Code.", "Sign in there and compare this code."), "MatText.Muted"), code,
                Row(Ui.Button("external", T("Browser noch einmal öffnen", "Open the browser again"), () => Ui.OpenExternal(start.VerificationUrl)), Ui.Button("x", T("Abbrechen", "Cancel"), () => _connecting?.Cancel()))
            }
        };
    }
}
