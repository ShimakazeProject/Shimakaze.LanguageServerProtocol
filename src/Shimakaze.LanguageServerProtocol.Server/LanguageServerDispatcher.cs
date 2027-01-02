using System.Diagnostics;
using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.Progress;

using DispatchHandler = System.Func<System.Text.Json.JsonElement, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<System.Text.Json.JsonElement?>>;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Dispatches LSP messages after enforcing response routing, lifecycle gating, cancellation
/// linking, and pending task tracking.
/// </summary>
public interface ILanguageServerDispatcher
{
    /// <summary>
    /// Creates the handlers that implement the built-in LSP lifecycle, trace, and cancellation messages.
    /// </summary>
    /// <returns>The method-to-handler pairs to register on the server.</returns>
    IEnumerable<KeyValuePair<string, JsonRpcHandler>> GetBuiltInHandlers();

    /// <summary>
    /// Dispatches a parsed LSP message, delegating individual requests and notifications to the
    /// underlying JSON-RPC dispatcher.
    /// </summary>
    /// <param name="message">The parsed message.</param>
    /// <param name="dispatchAsync">The delegate that performs JSON-RPC dispatch for a single request or notification.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The serialized reply, or <see langword="null"/> when no reply is required.</returns>
    ValueTask<JsonElement?> DispatchAsync(JsonElement message, DispatchHandler dispatchAsync, CancellationToken cancellationToken = default);
}

/// <summary>
/// Default thread-safe implementation of <see cref="ILanguageServerDispatcher"/>.
/// </summary>
/// <param name="options">The server options.</param>
/// <param name="lifecycle">The lifecycle service.</param>
/// <param name="cancellationTracker">The tracker for in-flight request cancellations.</param>
/// <param name="connection">The connection service.</param>
/// <param name="runner">The runner service.</param>
/// <param name="pendingTasks">The tracker of pending asynchronous tasks.</param>
public sealed class LanguageServerDispatcher(
    LanguageServerOptions options,
    ILanguageServerLifecycle lifecycle,
    IRequestCancellationTracker cancellationTracker,
    ILanguageServerConnection connection,
    ILanguageServerRunner runner,
    IPendingTaskTracker pendingTasks) : ILanguageServerDispatcher
{
    private readonly LanguageServerOptions _options = options;
    private readonly ILanguageServerLifecycle _lifecycle = lifecycle;
    private readonly IRequestCancellationTracker _cancellationTracker = cancellationTracker;
    private readonly ILanguageServerConnection _connection = connection;
    private readonly ILanguageServerRunner _runner = runner;
    private readonly IPendingTaskTracker _pendingTasks = pendingTasks;

    /// <inheritdoc/>
    public IEnumerable<KeyValuePair<string, JsonRpcHandler>> GetBuiltInHandlers()
    {
        if (_options.SupportCancellation)
            yield return new(LspMethods.Notification.Cancel, HandleCancelRequestCore);

        yield return new(LspMethods.Notification.SetTrace, _lifecycle.HandleSetTraceAsync);

        if (_options.HandleLifecycle)
        {
            yield return new(LspMethods.Request.Initialize, WrapIfCancellationSupported(_lifecycle.HandleInitializeAsync));
            yield return new(LspMethods.Notification.Initialized, _lifecycle.HandleInitializedAsync);
            yield return new(LspMethods.Request.Shutdown, WrapIfCancellationSupported(_lifecycle.HandleShutdownAsync));
            yield return new(LspMethods.Notification.Exit, HandleExitCore);
        }
    }

    /// <inheritdoc/>
    public ValueTask<JsonElement?> DispatchAsync(JsonElement message, DispatchHandler dispatchAsync, CancellationToken cancellationToken = default)
    {
        var task = DispatchCoreAsync(message, dispatchAsync, cancellationToken);
        if (!task.IsCompleted)
            _pendingTasks.Track(task);

        return new ValueTask<JsonElement?>(task);
    }

    private JsonRpcHandler WrapIfCancellationSupported(JsonRpcHandler handler)
        => _options.SupportCancellation
            ? _cancellationTracker.WrapHandler(handler)
            : handler;

    private async Task<JsonElement?> DispatchCoreAsync(JsonElement message, DispatchHandler dispatchAsync, CancellationToken cancellationToken)
        => message.ValueKind switch
        {
            JsonValueKind.Object => await DispatchSingleAsync(message, dispatchAsync, cancellationToken).ConfigureAwait(false),
            JsonValueKind.Array when message.GetArrayLength() is 0 => LanguageServerLifecycle.SerializeErrorResponse(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest),
            JsonValueKind.Array => await DispatchBatchAsync(message, dispatchAsync, cancellationToken).ConfigureAwait(false),
            _ => LanguageServerLifecycle.SerializeErrorResponse(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest),
        };

    private async Task<JsonElement?> DispatchBatchAsync(JsonElement message, DispatchHandler dispatchAsync, CancellationToken cancellationToken)
    {
        List<JsonElement> responses = [];
        int length = message.GetArrayLength();
        for (int i = 0; i < length; i++)
        {
            var reply = await DispatchSingleAsync(message[i], dispatchAsync, cancellationToken).ConfigureAwait(false);
            if (reply is { } element)
                responses.Add(element);
        }

        return responses.Count switch
        {
            0 => null,
            1 => responses[0],
            _ => WriteJsonArray(responses),
        };
    }

    private async Task<JsonElement?> DispatchSingleAsync(JsonElement message, DispatchHandler dispatchAsync, CancellationToken cancellationToken)
    {
        if (message.ValueKind is not JsonValueKind.Object)
            return LanguageServerLifecycle.SerializeErrorResponse(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);

        if (!message.TryGetProperty("method", out var methodElement))
        {
            if (_connection.TryHandleInboundResponse(message))
                return null;

            return LanguageServerLifecycle.SerializeErrorResponse(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);
        }

        if (methodElement.ValueKind is not JsonValueKind.String)
            return LanguageServerLifecycle.SerializeErrorResponse(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);

        string? method = methodElement.GetString();
        Debug.Assert(method is not null);

        JsonRpcId? id = null;
        if (message.TryGetProperty("id", out var idElement))
        {
            try
            {
                id = idElement.Deserialize(JsonRpcJsonSerializerContext.Default.JsonRpcId);
            }
            catch (JsonException)
            {
                return LanguageServerLifecycle.SerializeErrorResponse(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);
            }
        }

        if (!_lifecycle.TryValidateLifecycle(method, id, out var lifecycleError))
            return lifecycleError;

        if (!_runner.TryCreateDispatchCancellationTokenSource(cancellationToken, out var dispatchCts))
        {
            cancellationToken.ThrowIfCancellationRequested();

            return id is null
                ? null
                : LanguageServerLifecycle.SerializeErrorResponse(id.Value, JsonRpcErrorCode.InvalidRequest, "The language server has exited or been disposed.");
        }

        using (dispatchCts)
            return await dispatchAsync(message, dispatchCts.Token).ConfigureAwait(false);
    }

    private Task HandleExitCore(JsonRpcContext context)
    {
        bool shouldRaiseEvent = _lifecycle.MarkExited();
        _runner.SignalExit();
        _connection.FailAllPendingRequests(new InvalidOperationException("The language server received an exit notification; pending requests were aborted."));
        if (shouldRaiseEvent)
            _lifecycle.RaiseExitRequested();

        return Task.CompletedTask;
    }

    private Task HandleCancelRequestCore(JsonRpcContext context)
    {
        CancelParams? cancelParams;
        try
        {
            cancelParams = JsonRpcMessageHelpers.DeserializeParams<CancelParams>(context.Request.Params, _options.JsonOptions);
        }
        catch (JsonException)
        {
            return Task.CompletedTask;
        }

        if (cancelParams is null)
            return Task.CompletedTask;

        var targetId = ConvertId(cancelParams.Id);
        if (targetId.Value is null)
            return Task.CompletedTask;

        _cancellationTracker.CancelRequest(targetId);
        return Task.CompletedTask;
    }

    private static JsonRpcId ConvertId(ProgressToken token)
        => token switch
        {
            int i => i,
            string s => s,
            _ => JsonRpcId.Null,
        };

    private static JsonElement WriteJsonArray(List<JsonElement> items)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartArray();
            foreach (var item in items)
                item.WriteTo(writer);
            writer.WriteEndArray();
        }

        return JsonElement.Parse(stream.ToArray());
    }
}