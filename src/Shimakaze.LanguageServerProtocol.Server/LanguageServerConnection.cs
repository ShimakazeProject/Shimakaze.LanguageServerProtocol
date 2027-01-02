using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.Progress;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Sends JSON-RPC notifications and requests from the language server to the client and correlates inbound responses.
/// </summary>
public interface ILanguageServerConnection
{
    /// <summary>
    /// Raised when an inbound response does not match any pending outbound request.
    /// </summary>
    event EventHandler<UnmatchedResponseEventArgs>? UnmatchedResponseReceived;

    /// <summary>
    /// Sends a notification with typed parameters to the client.
    /// </summary>
    /// <typeparam name="T">The type of the notification parameters.</typeparam>
    /// <param name="method">The name of the method to invoke on the client.</param>
    /// <param name="parameters">The notification parameters.</param>
    void SendNotification<T>(string method, T parameters);

    /// <summary>
    /// Asynchronously sends a notification with typed parameters to the client.
    /// </summary>
    /// <typeparam name="T">The type of the notification parameters.</typeparam>
    /// <param name="method">The name of the method to invoke on the client.</param>
    /// <param name="parameters">The notification parameters.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A value task representing the asynchronous send operation.</returns>
    ValueTask SendNotificationAsync<T>(string method, T parameters, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a request with typed parameters to the client and awaits its response.
    /// </summary>
    /// <typeparam name="TResult">The expected result type.</typeparam>
    /// <typeparam name="TParams">The type of the request parameters.</typeparam>
    /// <param name="method">The name of the method to invoke on the client.</param>
    /// <param name="parameters">The request parameters.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The result, or the default value when the result is null.</returns>
    Task<TResult?> SendRequestAsync<TResult, TParams>(string method, TParams parameters, CancellationToken cancellationToken = default);

    /// <summary>
    /// Handles an inbound JSON-RPC response and completes the matching pending outbound request.
    /// </summary>
    /// <param name="message">The parsed JSON-RPC message.</param>
    /// <returns><see langword="true"/> if the message was recognized as a response; otherwise, <see langword="false"/>.</returns>
    bool TryHandleInboundResponse(JsonElement message);

    /// <summary>
    /// Fails all pending outbound requests with the specified exception.
    /// </summary>
    /// <param name="exception">The exception to complete pending requests with.</param>
    void FailAllPendingRequests(Exception exception);
}

/// <summary>
/// Default thread-safe implementation of <see cref="ILanguageServerConnection"/>.
/// </summary>
/// <param name="options">The server options.</param>
/// <param name="messageSender">The transport sender for outgoing serialized messages.</param>
/// <param name="lifecycle">The lifecycle service.</param>
/// <param name="pendingTasks">The tracker of pending asynchronous tasks.</param>
public sealed class LanguageServerConnection(
    LanguageServerOptions options,
    IMessageSender messageSender,
    ILanguageServerLifecycle lifecycle,
    IPendingTaskTracker pendingTasks) : ILanguageServerConnection
{
    private readonly LanguageServerOptions _options = options;
    private readonly IMessageSender _messageSender = messageSender;
    private readonly ILanguageServerLifecycle _lifecycle = lifecycle;
    private readonly IPendingTaskTracker _pendingTasks = pendingTasks;
    private readonly ConcurrentDictionary<JsonRpcId, TaskCompletionSource<JsonRpcResponse>> _pendingRequests = new(JsonRpcIdEqualityComparer.Instance);
    private long _nextRequestId;

    /// <inheritdoc/>
    public event EventHandler<UnmatchedResponseEventArgs>? UnmatchedResponseReceived;

    private JsonSerializerOptions JsonOptions => _options.JsonOptions;

    /// <inheritdoc/>
    public void SendNotification<T>(string method, T parameters)
        => PostRequest(JsonRpcRequest.CreateNotification(method, JsonRpcMessageHelpers.ToParams(parameters, JsonOptions)));

    /// <inheritdoc/>
    public ValueTask SendNotificationAsync<T>(string method, T parameters, CancellationToken cancellationToken = default)
        => PostRequestAsync(JsonRpcRequest.CreateNotification(method, JsonRpcMessageHelpers.ToParams(parameters, JsonOptions)), cancellationToken);

    /// <inheritdoc/>
    public Task<TResult?> SendRequestAsync<TResult, TParams>(string method, TParams parameters, CancellationToken cancellationToken = default)
        => SendRequestCoreAsync<TResult>(JsonRpcRequest.Create(method, Interlocked.Increment(ref _nextRequestId), JsonRpcMessageHelpers.ToParams(parameters, JsonOptions)), cancellationToken);

    /// <inheritdoc/>
    public bool TryHandleInboundResponse(JsonElement message)
    {
        bool hasResult = message.TryGetProperty("result", out var resultElement);
        bool hasError = message.TryGetProperty("error", out var errorElement);
        if (!hasResult
            && !hasError)
        {
            return false;
        }

        // A JSON-RPC Response must carry an id and mutually exclusive result/error members; do not
        // reply with InvalidRequest to malformed responses to avoid response loops.
        if (!message.TryGetProperty("id", out var idElement)
            || (hasResult
                && hasError))
        {
            return true;
        }

        JsonRpcId id;
        try
        {
            id = idElement.Deserialize(JsonRpcJsonSerializerContext.Default.JsonRpcId);
        }
        catch (JsonException)
        {
            return true;
        }

        JsonRpcResponse response;
        if (hasError)
        {
            JsonRpcError? error;
            try
            {
                error = errorElement.Deserialize(JsonRpcJsonSerializerContext.Default.JsonRpcError);
            }
            catch (JsonException)
            {
                error = null;
            }

            error ??= JsonRpcError.FromCode(JsonRpcErrorCode.InternalError, "The client returned a malformed error response.");
            response = JsonRpcResponse.Failure(id, error);
        }
        else
        {
            response = JsonRpcResponse.Success(id, resultElement.Clone());
        }

        if (_pendingRequests.TryRemove(id, out var completion))
            completion.TrySetResult(response);
        else
            UnmatchedResponseReceived?.Invoke(this, new UnmatchedResponseEventArgs(response));

        return true;
    }

    /// <inheritdoc/>
    public void FailAllPendingRequests(Exception exception)
    {
        foreach (var pair in _pendingRequests)
        {
            if (_pendingRequests.TryRemove(pair.Key, out var completion))
                completion.TrySetException(exception);
        }
    }

    private async Task<TResult?> SendRequestCoreAsync<TResult>(JsonRpcRequest request, CancellationToken cancellationToken)
    {
        if (!request.Id.HasValue)
            throw new InvalidOperationException("A request must have an id.");

        EnsureNotTerminated();

        var id = request.Id.Value;
        TaskCompletionSource<JsonRpcResponse> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!_pendingRequests.TryAdd(id, completion))
            throw new InvalidOperationException($"A pending request with id '{id}' already exists.");

        try
        {
            EnsureNotTerminated();
            await PostRequestAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _pendingRequests.TryRemove(id, out _);
            throw;
        }

        JsonRpcResponse response;
        try
        {
            response = await PendingTaskTracker.AwaitWithCancellationAsync(completion.Task, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _pendingRequests.TryRemove(id, out _);
            TrySendOutboundCancelNotification(id);
            throw;
        }

        if (response.Error is { } error)
            throw new JsonRpcException((int)error.Code, error.Message, error.Data);

        var result = response.Result;
        if (result is null)
            return default;

        return DeserializeResult(result.Value, JsonOptions.GetTypeInfo<TResult>());
    }

    private void PostRequest(JsonRpcRequest request)
    {
        var task = PostRequestAsync(request, CancellationToken.None);
        if (!task.IsCompletedSuccessfully)
            _pendingTasks.Track(task.AsTask());
    }

    private ValueTask PostRequestAsync(JsonRpcRequest request, CancellationToken cancellationToken = default)
        => PostMessageAsync(JsonSerializer.SerializeToElement(request, JsonRpcJsonSerializerContext.Default.JsonRpcRequest), cancellationToken);

    private void EnsureNotTerminated()
    {
        if (_lifecycle.IsDisposed)
            ThrowObjectDisposed();

        if (_lifecycle.State is LanguageServerState.Exited)
            throw new InvalidOperationException("The language server has exited and cannot send requests.");
    }

    private static void ThrowObjectDisposed()
        => throw new ObjectDisposedException(nameof(LanguageServer));

    private void TrySendOutboundCancelNotification(JsonRpcId id)
    {
        if (_lifecycle.IsDisposed
            || _lifecycle.State is LanguageServerState.Exited)
        {
            return;
        }

        ProgressToken? token = id.Value switch
        {
            long l and >= int.MinValue and <= int.MaxValue => (int)l,
            string s => s,
            _ => null,
        };

        if (token is null)
            return;

        try
        {
            var cancelRequest = JsonRpcRequest.CreateNotification(
                LspMethods.Notification.Cancel,
                JsonRpcMessageHelpers.ToParams(new CancelParams { Id = token.Value }, JsonOptions));
            PostRequest(cancelRequest);
        }
        catch (Exception)
        {
            // Failure to send the cancel notification must not mask the original OperationCanceledException.
        }
    }

    private static TResult? DeserializeResult<TResult>(JsonElement element, JsonTypeInfo<TResult> typeInfo)
    {
        if (typeof(TResult) == typeof(JsonElement))
            return (TResult)(object)element;

        return element.ValueKind is JsonValueKind.Null
            ? default
            : element.Deserialize(typeInfo);
    }

    private ValueTask PostMessageAsync(JsonElement element, CancellationToken cancellationToken)
        => _messageSender.SendAsync(element.GetRawText(), cancellationToken);
}