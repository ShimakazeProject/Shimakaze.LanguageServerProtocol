using System.Diagnostics.CodeAnalysis;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Coordinates running the language server, shutdown cancellation, and disposal.
/// </summary>
public interface ILanguageServerRunner : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// Runs the server until exit, cancellation, or disposal.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the server stops and pending tasks finish.</returns>
    Task RunAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Signals that the server should exit and cancels in-flight work.
    /// </summary>
    void SignalExit();

    /// <summary>
    /// Creates a cancellation token source linked to server shutdown for a single dispatch.
    /// </summary>
    /// <param name="callerToken">The token supplied by the caller.</param>
    /// <param name="linkedCts">The created token source, or <see langword="null"/> when the server has exited or been disposed.</param>
    /// <returns><see langword="true"/> if the token source was created; otherwise, <see langword="false"/>.</returns>
    bool TryCreateDispatchCancellationTokenSource(CancellationToken callerToken, [NotNullWhen(true)] out CancellationTokenSource? linkedCts);

    /// <summary>
    /// Cancels the token used to stop in-flight dispatches.
    /// </summary>
    void CancelShutdownToken();

    /// <summary>
    /// Shuts down the runner and releases its resources. Idempotent across repeated calls.
    /// </summary>
    void Shutdown();

    /// <summary>
    /// Shuts down the runner, releases its resources, and waits for tracked pending tasks to finish.
    /// Idempotent across repeated calls.
    /// </summary>
    /// <returns>A value task that completes when shutdown and pending tasks have finished.</returns>
    ValueTask ShutdownAsync();
}

/// <summary>
/// Default thread-safe implementation of <see cref="ILanguageServerRunner"/>.
/// </summary>
/// <param name="lifecycle">The lifecycle service.</param>
/// <param name="connection">The connection service.</param>
/// <param name="cancellationTracker">The tracker for in-flight request cancellations.</param>
/// <param name="pendingTasks">The tracker of pending asynchronous tasks.</param>
public sealed class LanguageServerRunner(
    ILanguageServerLifecycle lifecycle,
    ILanguageServerConnection connection,
    IRequestCancellationTracker cancellationTracker,
    IPendingTaskTracker pendingTasks) : ILanguageServerRunner
{
    private readonly ILanguageServerLifecycle _lifecycle = lifecycle;
    private readonly ILanguageServerConnection _connection = connection;
    private readonly IRequestCancellationTracker _cancellationTracker = cancellationTracker;
    private readonly IPendingTaskTracker _pendingTasks = pendingTasks;
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly TaskCompletionSource _exitTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _shutdownCtsDisposed;

    /// <inheritdoc/>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (_lifecycle.IsDisposed
            || _lifecycle.State is LanguageServerState.Exited)
        {
            await _pendingTasks.WaitForCompletionAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        using var registration = cancellationToken.Register(CancelShutdownToken);
        try
        {
            await PendingTaskTracker.AwaitWithCancellationAsync(_exitTcs.Task, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CancelShutdownToken();
            await _pendingTasks.WaitForCompletionAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void SignalExit()
    {
        CancelShutdownToken();
        _cancellationTracker.CancelAll();
        _exitTcs.TrySetResult();
    }

    /// <inheritdoc/>
    public bool TryCreateDispatchCancellationTokenSource(CancellationToken callerToken, [NotNullWhen(true)] out CancellationTokenSource? linkedCts)
    {
        using (_lock.EnterScope())
        {
            if (_shutdownCtsDisposed
                || _lifecycle.IsDisposed
                || _lifecycle.State is LanguageServerState.Exited)
            {
                linkedCts = null;
                return false;
            }

            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken, _shutdownCts.Token);
            return true;
        }
    }

    /// <inheritdoc/>
    public void CancelShutdownToken()
    {
        using (_lock.EnterScope())
        {
            if (!_shutdownCtsDisposed
                && !_shutdownCts.IsCancellationRequested)
            {
                _shutdownCts.Cancel();
            }
        }
    }

    /// <inheritdoc/>
    public void Shutdown()
    {
        if (!_lifecycle.TryBeginDispose())
            return;

        using (_lock.EnterScope())
        {
            if (!_shutdownCtsDisposed)
            {
                _shutdownCtsDisposed = true;
                try
                {
                    if (!_shutdownCts.IsCancellationRequested)
                        _shutdownCts.Cancel();
                }
                finally
                {
                    _shutdownCts.Dispose();
                }
            }
        }

        _cancellationTracker.CancelAll();
        _connection.FailAllPendingRequests(new ObjectDisposedException(nameof(LanguageServer), "The language server has been disposed; pending requests were aborted."));
        _exitTcs.TrySetResult();
    }

    /// <inheritdoc/>
    public async ValueTask ShutdownAsync()
    {
        Shutdown();
        await _pendingTasks.WaitForCompletionAsync().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void Dispose() => Shutdown();

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => ShutdownAsync();
}