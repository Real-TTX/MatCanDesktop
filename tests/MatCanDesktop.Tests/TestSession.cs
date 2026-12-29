using Avalonia.Headless;

namespace MatCanDesktop.Tests;

/// <summary>A window system of its own for one test.</summary>
internal sealed class TestSession : IDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));

    public Task<T> Dispatch<T>(Func<T> work, CancellationToken cancel) => _session.Dispatch(work, cancel);
    public Task<T> Dispatch<T>(Func<Task<T>> work, CancellationToken cancel) => _session.Dispatch(work, cancel);

    // Avalonia 11.3 may make the session before it knows the task it runs in (StartNew, a race). Dispose has ended it by then and only cannot wait for that task.
    public void Dispose()
    {
        try { _session.Dispose(); }
        catch (NullReferenceException) { Thread.Sleep(500); }
    }
}
