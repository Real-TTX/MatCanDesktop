using MatCanDesktop.Core.Business;
using MatCanDesktop.Core.Infrastructure;

namespace MatCanDesktop.Tests;

/// <summary>A MatCan with folders of its own that go with it.</summary>
public sealed class TestApp : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("matcan-test-").FullName;

    public TestApp()
    {
        Core = new MatCanApp(new AppPaths(Path.Combine(_root, "data")) { IsSeparate = true }, "test", time: Time);
        Core.UseFolder(Folder("Designs"));
    }

    public Clock Time { get; } = new();
    public MatCanApp Core { get; }
    public string Folder(string name) => Path.Combine(_root, name);

    public async ValueTask DisposeAsync()
    {
        await Core.DisposeAsync();
        for (var attempt = 1; ; attempt++)
        {
            try { Directory.Delete(_root, recursive: true); return; }
            catch (Exception exception) when (attempt < 20 && exception is IOException or UnauthorizedAccessException && attempt < 20) { await Task.Delay(100).ConfigureAwait(false); }
        }
    }
}

public sealed class Clock : TimeProvider
{
    private DateTimeOffset? _stopped;

    public TimeSpan Ahead { get; set; }
    /// <summary>What happens from now on happens at the same moment; only <see cref="Ahead"/> still moves it.</summary>
    public void Stop() => _stopped = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => (_stopped ?? DateTimeOffset.UtcNow) + Ahead;
}
