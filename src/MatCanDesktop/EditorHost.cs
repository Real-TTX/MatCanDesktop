using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MatCanDesktop.Core.Editor;

namespace MatCanDesktop;

/// <summary>What the editor asks of the program, handed to the window on its own thread.</summary>
internal sealed class EditorHost(MainWindow window) : IEditorHost
{
    /// <summary>Set by the threads of the service: the end of Windows does not wait for a window.</summary>
    public ManualResetEventSlim HasLeft { get; } = new();

    public void Leave(EditorExit exit, long? design)
    {
        HasLeft.Set();
        Ui.Post(() => window.OnLeft(exit, design));
    }

    public void Lose(string message)
    {
        HasLeft.Set();
        Ui.Post(() => window.OnLost(message));
    }

    public void Open(Uri address) => Ui.Post(() => Ui.OpenExternal(address.ToString()));
    public void Stay(string save) => Ui.Post(() => window.OnStayed(save));
    public void Report(EditorState state) => Ui.Post(() => window.OnReported(state));
    public void Describe(EditorOptions options) => Ui.Post(() => window.OnDescribed(options));
    public void Describe(EditorSide side) => Ui.Post(() => window.OnDescribed(side));
    public void Describe(EditorFoot foot) => Ui.Post(() => window.OnDescribed(foot));
    public void Describe(EditorDialogs dialogs) => Ui.Post(() => window.OnDescribed(dialogs));
    public void Describe(EditorPrint print) => Ui.Post(() => window.OnDescribed(print));
    public void Picture(string name, byte[] png, double scale, bool isMask) => Ui.Post(() => window.OnPicture(name, png, scale, isMask));
    public void Touch() => Ui.Post(window.OnPagePressed);

    public Task SaveAsync(string name, byte[] content) => Dispatcher.UIThread.InvokeAsync(() => window.SaveFileAsync(name, content));

    public Task<IReadOnlyList<PickedFile>> PickAsync(string accept, bool isMultiple) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        var files = await window.Storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = isMultiple, FileTypeFilter = TypesOf(accept) });
        var picked = new List<PickedFile>();
        foreach (var file in files) picked.Add(new PickedFile(file.Name, await file.ReadAsync()));
        return (IReadOnlyList<PickedFile>)picked;
    });

    public async Task PrintAsync(string name, byte[] pdf)
    {
        if (OperatingSystem.IsMacOS())
        {
            // After the answer: the print window keeps this thread until it is closed.
            Ui.Post(() => Browser.Mac.Print(pdf));
            return;
        }
        var file = Path.Combine(Directory.CreateTempSubdirectory("matcan-").FullName, name);
        await File.WriteAllBytesAsync(file, pdf);
        Ui.OpenExternal(file);
    }

    /// <summary>"image/*,.svg" of a field of the page, as the file window wants it.</summary>
    internal static IReadOnlyList<FilePickerFileType>? TypesOf(string accept)
    {
        var parts = accept.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var patterns = parts.SelectMany(part => part switch
        {
            "image/*" => ["*.png", "*.jpg", "*.jpeg", "*.svg", "*.webp", "*.gif"],
            "image/jpeg" => ["*.jpg", "*.jpeg"],
            "image/svg+xml" => ["*.svg"],
            "text/plain" => ["*.txt"],
            _ when part.StartsWith('.') => ["*" + part],
            _ when part.Split('/') is [_, { } kind] && kind != "*" => ["*." + kind],
            _ => Array.Empty<string>()
        }).Distinct().ToList();
        return patterns.Count == 0 ? null : [new FilePickerFileType(T("Passende Dateien", "Matching files")) { Patterns = patterns }];
    }
}

internal static class StorageFiles
{
    public static async Task<byte[]> ReadAsync(this IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        using var content = new MemoryStream();
        await stream.CopyToAsync(content);
        return content.ToArray();
    }
}
