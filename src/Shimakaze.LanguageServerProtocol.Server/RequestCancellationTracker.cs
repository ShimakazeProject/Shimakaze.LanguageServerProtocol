using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Tracks in-flight inbound JSON-RPC requests so they can be cancelled by <c>$/cancelRequest</c>
/// or server shutdown.
/// </summary>
public interface IRequestCancellationTracker
{
    /// <summary>
    /// Begins tracking an in-flight request and returns a handle owning its linked cancellation token.
    /// </summary>
    /// <param name="id">The JSON-RPC identifier of the request.</param>
    /// <param name="cancellationToken">The parent cancellation token, such as the server shutdown token.</param>
    /// <returns>A handle that exposes the request cancellation token and unregisters the request on disposal.</returns>
    RequestCancellationHandle BeginRequest(JsonRpcId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to cancel the tracked request identified by <paramref name="id"/>.
    /// </summary>
    /// <param name="id">The JSON-RPC identifier of the request to cancel.</param>
    /// <returns>The outcome of the cancellation attempt.</returns>
    CancelRequestResult CancelRequest(JsonRpcId id);

    /// <summary>
    /// Cancels all currently tracked in-flight requests.
    /// </summary>
    void CancelAll();

    /// <summary>
    /// Wraps a JSON-RPC handler so each request with an identifier receives a tracked cancellation
    /// token and produces an LSP <see cref="LSPErrorCodes.RequestCancelled"/> error when cancelled.
    /// </summary>
    /// <param name="handler">The handler to wrap.</param>
    /// <returns>The wrapped handler.</returns>
    JsonRpcHandler WrapHandler(JsonRpcHandler handler);
}

/// <summary>
/// Represents an active request cancellation registration whose resources are released on disposal.
/// </summary>
/// <param name="token">The cancellation token for the tracked request.</param>
/// <param name="onDispose">Optional cleanup action invoked once when this handle is disposed.</param>
public sealed class RequestCancellationHandle(CancellationToken token, Action? onDispose = null) : IDisposable
{
    private Action? _onDispose = onDispose;

    /// <summary>
    /// Gets the cancellation token linked to both the parent token and <c>$/cancelRequest</c>.
    /// </summary>
    public CancellationToken Token { get; } = token;

    /// <inheritdoc/>
    public void Dispose()
        => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
}

/// <summary>
/// Default thread-safe implementation of <see cref="IRequestCancellationTracker"/>.
/// </summary>
public sealed class RequestCancellationTracker : IRequestCancellationTracker
{
    private readonly ConcurrentDictionary<JsonRpcId, RequestCancellationEntry> _entries = new(JsonRpcIdEqualityComparer.Instance);

    /// <inheritdoc/>
    [SuppressMessage("IDisposableAnalyzers", "IDISP001", Justification = "Ownership of the created entry is transferred to the returned RequestCancellationHandle, which disposes it.")]
    public RequestCancellationHandle BeginRequest(JsonRpcId id, CancellationToken cancellationToken = default)
    {
        if (id.Value is null)
            return new RequestCancellationHandle(cancellationToken);

        RequestCancellationEntry entry = new(cancellationToken);
        _entries[id] = entry;

        return new RequestCancellationHandle(
            entry.Token,
            () =>
            {
                ((ICollection<KeyValuePair<JsonRpcId, RequestCancellationEntry>>)_entries)
                    .Remove(new KeyValuePair<JsonRpcId, RequestCancellationEntry>(id, entry));
                entry.Dispose();
            });
    }

    /// <inheritdoc/>
    public CancelRequestResult CancelRequest(JsonRpcId id)
    {
        if (id.Value is null
            || !_entries.TryGetValue(id, out var entry))
        {
            return CancelRequestResult.NotFound;
        }

        return entry.TryCancel();
    }

    /// <inheritdoc/>
    public void CancelAll()
    {
        foreach (var pair in _entries)
            pair.Value.TryCancel();
    }

    /// <inheritdoc/>
    public JsonRpcHandler WrapHandler(JsonRpcHandler handler)
        => async context =>
        {
            if (context.Request.Id is not { } id)
            {
                await handler(context).ConfigureAwait(false);
                return;
            }

            using var handle = BeginRequest(id, context.CancellationToken);
            JsonRpcContext requestContext = new(context.Request, handle.Token);
            try
            {
                await handler(requestContext).ConfigureAwait(false);
                context.Response = requestContext.Response;
            }
            catch (OperationCanceledException) when (handle.Token.IsCancellationRequested
                && !context.CancellationToken.IsCancellationRequested)
            {
                context.Response = JsonRpcResponse.Failure(
                    id,
                    JsonRpcError.FromCode((JsonRpcErrorCode)(int)LSPErrorCodes.RequestCancelled, "The request was cancelled."));
            }
        };

    private sealed class RequestCancellationEntry(CancellationToken parentToken) : IDisposable
    {
        private readonly Lock _lock = new();
        private readonly CancellationTokenSource _cts = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        private bool _completed;
        private bool _cancelled;
        private bool _cancelling;
        private bool _disposed;

        public CancellationToken Token => _cts.Token;

        public CancelRequestResult TryCancel()
        {
            using (_lock.EnterScope())
            {
                if (_completed)
                    return CancelRequestResult.AlreadyCompleted;

                if (_cancelled)
                    return CancelRequestResult.AlreadyCancelled;

                _cancelled = true;
                _cancelling = true;
            }

            try
            {
                _cts.Cancel();
            }
            finally
            {
                using (_lock.EnterScope())
                {
                    _cancelling = false;
                    if (_completed
                        && !_disposed)
                    {
                        _disposed = true;
                        _cts.Dispose();
                    }
                }
            }

            return CancelRequestResult.Cancelled;
        }

        public void Dispose()
        {
            using (_lock.EnterScope())
            {
                if (_completed)
                    return;

                _completed = true;
                if (!_cancelling
                    && !_disposed)
                {
                    _disposed = true;
                    _cts.Dispose();
                }
            }
        }
    }
}