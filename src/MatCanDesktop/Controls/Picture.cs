using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Svg.Skia;

namespace MatCanDesktop.Controls;

/// <summary>A picture that is read when it comes on the screen and given back when it leaves.</summary>
internal sealed class Picture : Decorator
{
    private static readonly SemaphoreSlim Readers = new(4);
    private readonly Image _image = new();
    private readonly Func<Bitmap?> _read;
    private CancellationTokenSource? _reading;

    /// <param name="open">Called on another thread; null when there is no picture.</param>
    public Picture(Func<byte[]?> open, bool isSvg = false)
    {
        _read = () => open() is not { Length: > 0 } bytes ? null : isSvg ? FromSvg(bytes) : new Bitmap(new MemoryStream(bytes));
        Child = _image;
    }

    /// <summary>The same picture as a PNG, which is what a server takes; null when it is none.</summary>
    public static byte[]? AsPng(byte[]? picture)
    {
        if (picture is null || picture.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return picture;
        using var bitmap = SKBitmap.Decode(picture);
        using var written = bitmap?.Encode(SKEncodedImageFormat.Png, 100);
        return written?.ToArray();
    }

    /// <summary>For tests.</summary>
    public bool HasPicture => _image.Source is not null;

    public static Picture OfFile(string file) => new(() => File.ReadAllBytes(file));

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _ = ReadAsync(_reading = new CancellationTokenSource());
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _reading?.Cancel();
        var shown = _image.Source as Bitmap;
        _image.Source = null;
        shown?.Dispose();
    }

    private async Task ReadAsync(CancellationTokenSource reading)
    {
        Bitmap? bitmap = null;
        try
        {
            await Readers.WaitAsync(reading.Token);
            try { bitmap = await Task.Run(_read, reading.Token); }
            finally { Readers.Release(); }
        }
        catch (OperationCanceledException) { }
        // A tile without its picture is still a tile.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Xml.XmlException) { }
        if (reading.IsCancellationRequested) bitmap?.Dispose();
        else _image.Source = bitmap;
    }

    private static Bitmap? FromSvg(byte[] bytes)
    {
        using var svg = new SKSvg();
        if (svg.Load(new MemoryStream(bytes)) is not { CullRect: { Width: > 0, Height: > 0 } size }) return null;
        var scale = 320 / Math.Max(size.Width, size.Height);
        using var png = new MemoryStream();
        svg.Save(png, SKColors.Transparent, SKEncodedImageFormat.Png, 100, scale, scale);
        png.Position = 0;
        return new Bitmap(png);
    }
}
