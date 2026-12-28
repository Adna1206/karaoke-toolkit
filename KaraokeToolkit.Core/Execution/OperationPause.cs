namespace KaraokeToolkit.Core.Execution;

/// <summary>A cooperative pause for one run, including its nested recipe steps and workers.</summary>
/// <remarks>Create and dispose in the run's execution context. A checkpoint only waits for
/// the matching token. Cancellation releases the wait and the caller handles it as usual.</remarks>
public sealed class OperationPause : IDisposable
{
    private sealed class Request
    {
        internal readonly TaskCompletionSource<bool> Reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static readonly AsyncLocal<OperationPause?> Current = new();
    private readonly OperationPause? previous = Current.Value;
    private readonly CancellationToken token;
    private readonly CancellationTokenRegistration registration;
    private readonly object gate = new();
    private volatile Request? pending;
    private bool disposed;

    public OperationPause(CancellationToken token)
    {
        this.token = token;
        registration = token.Register(Resume);
        Current.Value = this;
    }

    /// <summary>True once the worker stops at a safe boundary, false if the request ends first.</summary>
    public Task<bool> RequestAsync()
    {
        lock (gate)
        {
            if (disposed || token.IsCancellationRequested) return Task.FromResult(false);
            pending ??= new Request();
            return pending.Reached.Task;
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            if (pending == null) return;
            pending.Reached.TrySetResult(false);
            pending.Released.TrySetResult();
            pending = null;
        }
    }

    // Only call between units of work, before checking cancellation. Never stop inside publication.
    internal static Task WaitAsync(CancellationToken token)
    {
        var pause = Current.Value;
        if (pause == null || pause.token != token || pause.pending is not { } request)
            return Task.CompletedTask;
        request.Reached.TrySetResult(true);
        return request.Released.Task;
    }

    // Synchronous file operations already run on worker threads.
    internal static void Wait(CancellationToken token) => WaitAsync(token).GetAwaiter().GetResult();

    public void Dispose()
    {
        lock (gate) disposed = true;
        Resume();
        registration.Dispose();
        if (Current.Value == this) Current.Value = previous;
    }
}
