using System.Collections.Concurrent;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Tracks asynchronous work started by the language server so shutdown can wait for it to finish.
/// </summary>
public interface IPendingTaskTracker
{
    /// <summary>
    /// Starts tracking the specified task until it completes.
    /// </summary>
    /// <param name="task">The task to track.</param>
    void Track(Task task);

    /// <summary>
    /// Waits until all currently tracked tasks have completed.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when no tracked task remains pending.</returns>
    Task WaitForCompletionAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Default thread-safe implementation of <see cref="IPendingTaskTracker"/>.
/// </summary>
public sealed class PendingTaskTracker : IPendingTaskTracker
{
    private readonly ConcurrentDictionary<Task, byte> _tasks = new();

    /// <inheritdoc/>
    public void Track(Task task)
    {
        if (task.IsCompleted)
            return;

        if (!_tasks.TryAdd(task, 0))
            return;

        _ = task.ContinueWith(
            static (completedTask, state) =>
            {
                if (state is ConcurrentDictionary<Task, byte> pendingTasks)
                    pendingTasks.TryRemove(completedTask, out _);
            },
            _tasks,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <inheritdoc/>
    public async Task WaitForCompletionAsync(CancellationToken cancellationToken = default)
    {
        while (!_tasks.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var tasks = _tasks.Keys.ToArray();
            if (tasks.Length is 0)
                break;

            var waitTask = Task.WhenAll(tasks).ContinueWith(
                static _ => { },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            await AwaitWithCancellationAsync(waitTask, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static async Task AwaitWithCancellationAsync(Task task, CancellationToken cancellationToken)
    {
        if (task.IsCompleted
            || !cancellationToken.CanBeCanceled)
        {
            await task.ConfigureAwait(false);
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            static state =>
            {
                if (state is TaskCompletionSource source)
                    source.TrySetResult();
            },
            tcs);

        var completed = await Task.WhenAny(task, tcs.Task).ConfigureAwait(false);
        if (ReferenceEquals(completed, tcs.Task))
            cancellationToken.ThrowIfCancellationRequested();

        await task.ConfigureAwait(false);
    }

    internal static async Task<T> AwaitWithCancellationAsync<T>(Task<T> task, CancellationToken cancellationToken)
    {
        if (task.IsCompleted
            || !cancellationToken.CanBeCanceled)
        {
            return await task.ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            static state =>
            {
                if (state is TaskCompletionSource source)
                    source.TrySetResult();
            },
            tcs);

        var completed = await Task.WhenAny(task, tcs.Task).ConfigureAwait(false);
        if (ReferenceEquals(completed, tcs.Task))
            cancellationToken.ThrowIfCancellationRequested();

        return await task.ConfigureAwait(false);
    }
}