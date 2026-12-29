using System.Collections.Concurrent;
using System.Reflection;
using Avalonia.Headless;

namespace MatCanDesktop.Tests;

/// <summary>A window system of its own for one test.</summary>
internal sealed class TestSession : IDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));

    public Task<T> Dispatch<T>(Func<T> work, CancellationToken cancel) => _session.Dispatch(work, cancel);
    public Task<T> Dispatch<T>(Func<Task<T>> work, CancellationToken cancel) => _session.Dispatch(work, cancel);

    // Avalonia 11.3 may make the session before it knows the task it runs in (StartNew, a race). Dispose ends it then, but cannot wait for that task, and the
    // next session would start while this one still puts its fonts away: from there on no window has any. So wait here until its queue is through.
    public void Dispose()
    {
        using var isThrough = new ManualResetEventSlim();
        var queue = (BlockingCollection<(Action, ExecutionContext?)>)typeof(HeadlessUnitTestSession).GetField("_queue", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_session)!;
        queue.Add((isThrough.Set, null));
        if (!isThrough.Wait(TimeSpan.FromSeconds(60))) throw new TimeoutException("the session does not end");
        try { _session.Dispose(); }
        catch (NullReferenceException) { }
    }
}
