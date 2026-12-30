using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// A language server that implements the LSP 3.18 protocol on top of a
/// <see cref="JsonRpcServer"/>. It manages the lifecycle of the connection,
/// dispatches requests and notifications to registered handlers, correlates
/// responses to outgoing requests, supports cancelling requests through
/// <c>$/cancelRequest</c> and reports work done progress through <c>$/progress</c>.
/// </summary>
/// <remarks>
/// <para>
/// Create a server over an existing <see cref="JsonRpcServer"/> (or let one be created
/// automatically) and run it with <see cref="RunAsync"/>. Register handlers with
/// <see cref="Add(string, JsonRpcHandler)"/> or the delegate overloads; handler parameters
/// are bound from the <c>params</c> member of the request, and a single non-special
/// parameter receives the entire <c>params</c> object.
/// </para>
/// <para>
/// The server performs no IO of its own. Feed incoming JSON-RPC messages through
/// <see cref="RpcServer"/> (<c>RpcServer.DispatchAsync</c>) and send the returned
/// JSON back to the client. For a ready-made base-protocol (Content-Length framing) loop,
/// wire a BaseProtocolServer externally (see the example project).
/// </para>
/// </remarks>
public sealed class LanguageServer : IJsonRpcServer, IDisposable
{
    private const int StateUninitialized = 0;
    private const int StateInitialized = 1;
    private const int StateShutdown = 2;
    private const int StateExited = 3;
    private readonly LanguageServerOptions _options;
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly ConcurrentDictionary<JsonRpcId, CancellationTokenSource> _requestCancellations = new(JsonRpcIdEqualityComparer.Instance);
    private readonly ConcurrentDictionary<JsonRpcId, TaskCompletionSource<JsonRpcResponse>> _pendingRequests = new(JsonRpcIdEqualityComparer.Instance);
    private readonly List<Task> _pendingTasks = [];
    private readonly TaskCompletionSource _exitTcs = new();

    private long _nextRequestId;
    private volatile int _state;
    private bool _disposedValue;


    /// <summary>
    /// Initializes a new instance of the <see cref="LanguageServer"/> class over an existing
    /// <see cref="JsonRpcServer"/>.
    /// </summary>
    /// <param name="rpcServer">The JSON-RPC server used to dispatch messages.</param>
    /// <param name="options">The options of the server, or <see langword="null"/> for defaults.</param>
    public LanguageServer(JsonRpcServer rpcServer, LanguageServerOptions? options = null)
    {
        RpcServer = rpcServer;
        _options = options ?? new LanguageServerOptions();

        if (_options.SupportCancellation)
        {
            RpcServer.RequestCancellationTokenResolver = ResolveRequestCancellationToken;
            Add(LspMethods.Notification.Cancel, HandleCancelRequestCore);
        }

        Add(LspMethods.Notification.SetTrace, HandleSetTraceCore);

        if (_options.HandleLifecycle)
        {
            Add(LspMethods.Request.Initialize, HandleInitializeCore);
            Add(LspMethods.Request.Shutdown, HandleShutdownCore);
            Add(LspMethods.Notification.Exit, HandleExitCore);
        }
    }

    /// <summary>
    /// Raised when the <c>initialize</c> request has been processed.
    /// </summary>
    public event EventHandler? Initialized;

    /// <summary>
    /// Raised when the <c>shutdown</c> request has been processed.
    /// </summary>
    public event EventHandler? ShutdownRequested;

    /// <summary>
    /// Raised when the <c>exit</c> notification has been received.
    /// </summary>
    public event EventHandler? ExitRequested;

    /// <summary>
    /// Raised when the server has a JSON-RPC message to send to the client.
    /// The handler should transmit the JSON string over the transport (e.g. via
    /// <c>PostMessage</c> on a BaseProtocolServer).
    /// </summary>
    public event Action<string>? MessageToSend;

    /// <summary>
    /// Gets the underlying <see cref="JsonRpcServer"/> used to dispatch messages.
    /// </summary>
    public JsonRpcServer RpcServer { get; }

    /// <summary>
    /// Gets the <see cref="JsonSerializerOptions"/> used to serialize and deserialize messages.
    /// </summary>
    public JsonSerializerOptions JsonOptions => RpcServer.JsonOptions;

    /// <summary>
    /// Gets the provider used to resolve services for handler parameters, or
    /// <see langword="null"/> when no provider is configured.
    /// </summary>
    public IServiceProvider? Services => RpcServer.Services;

    /// <summary>
    /// Gets the trace setting received from the client through <c>$/setTrace</c>.
    /// </summary>
    public TraceValue Trace
    {
        get; private set
        {
            field = value;
            TraceChanged?.Invoke(this, new TraceChangedEventArgs(value));
        }
    } = TraceValue.Off;

    /// <summary>
    /// Raised when the trace setting changes through <c>$/setTrace</c>.
    /// </summary>
    public event EventHandler<TraceChangedEventArgs>? TraceChanged;

    /// <summary>
    /// Gets a value indicating whether the <c>initialize</c> request has been processed.
    /// </summary>
    public bool IsInitialized => _state >= StateInitialized;

    /// <summary>
    /// Gets a value indicating whether the <c>shutdown</c> request has been processed.
    /// </summary>
    public bool IsShutdownRequested => _state >= StateShutdown;

    /// <summary>
    /// Runs the server until the <c>exit</c> notification is received, cancellation is
    /// requested or the server is disposed. The caller is responsible for routing messages
    /// through <see cref="RpcServer"/> (e.g. <c>RpcServer.DispatchAsync</c>).
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the server stops.</returns>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        using var registration = cancellationToken.Register(_shutdownCts.Cancel);
        try
        {
            await _exitTcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _shutdownCts.Cancel();
            await WaitForPendingTasksAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Registers, or replaces, the handler of a method.
    /// </summary>
    /// <param name="method">The name of the method to handle.</param>
    /// <param name="handler">The handler to invoke.</param>
    /// <returns>The server, to allow chaining.</returns>
    public LanguageServer Add(string method, JsonRpcHandler handler)
    {
        RpcServer.Add(method, WrapHandler(handler));
        return this;
    }

    IJsonRpcServerEndpointRouter IJsonRpcServerEndpointRouter.Add(string method, JsonRpcHandler handler) => Add(method, handler);

    IJsonRpcServer IJsonRpcServer.Add(string method, JsonRpcHandler handler) => Add(method, handler);

    /// <inheritdoc/>
    public ValueTask<JsonElement?> DispatchAsync(string json, CancellationToken cancellationToken = default)
        => RpcServer.DispatchAsync(json, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<JsonElement?> DispatchAsync(JsonElement message, CancellationToken cancellationToken = default)
        => RpcServer.DispatchAsync(message, cancellationToken);

    /// <inheritdoc/>
    public bool Unregister(string method) => RpcServer.Unregister(method);

    /// <summary>
    /// Cancels the request with the given id. Handlers of the request observe the cancellation
    /// through their <see cref="CancellationToken"/>.
    /// </summary>
    /// <param name="id">The id of the request to cancel.</param>
    public void CancelRequest(JsonRpcId id)
    {
        if (_requestCancellations.TryGetValue(id, out var cts))
            cts.Cancel();
    }

    private CancellationToken ResolveRequestCancellationToken(JsonRpcRequest request, CancellationToken cancellationToken)
    {
        if (request.Id.HasValue)
            return _requestCancellations.GetOrAdd(request.Id.Value, static _ => new CancellationTokenSource()).Token;

        return cancellationToken;
    }

    private JsonRpcHandler WrapHandler(JsonRpcHandler handler) => async context =>
    {
        try
        {
            await handler(context).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (IsClientCancellation(context))
        {
            if (!context.Request.Id.HasValue)
                return;

            var id = context.Request.Id.Value;
            context.Response = JsonRpcResponse.Failure(
                id,
                JsonRpcError.FromCode(
                    (JsonRpcErrorCode)(int)LSPErrorCodes.RequestCancelled));
        }
        finally
        {
            if (context.Request.Id.HasValue)
            {
                if (_requestCancellations.TryRemove(context.Request.Id.Value, out var cts))
                    cts.Dispose();
            }
        }
    };

    private bool IsClientCancellation(JsonRpcContext context)
        => context.CancellationToken.IsCancellationRequested
            && !context.CancellationToken.Equals(_shutdownCts.Token)
            && context.Request.Id.HasValue;

    private Task HandleInitializeCore(JsonRpcContext context)
    {
        if (!context.Request.Id.HasValue)
            return Task.CompletedTask;

        var id = context.Request.Id.Value;

        if (_state != StateUninitialized)
        {
            context.Response = JsonRpcResponse.Failure(id, JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest, "The server has already been initialized."));
            return Task.CompletedTask;
        }

        InitializeResult result = new()
        {
            Capabilities = _options.Capabilities,
            ServerInfo = new ServerInfo
            {
                Name = _options.ServerName,
                Version = _options.ServerVersion,
            },
        };

        Interlocked.Exchange(ref _state, StateInitialized);
        Initialized?.Invoke(this, EventArgs.Empty);
        context.Response = JsonRpcResponse.Success(id, JsonSerializer.SerializeToElement(result, JsonOptions.GetTypeInfo<InitializeResult>()));
        return Task.CompletedTask;
    }

    private Task HandleShutdownCore(JsonRpcContext context)
    {
        if (!context.Request.Id.HasValue)
            return Task.CompletedTask;

        var id = context.Request.Id.Value;

        Interlocked.Exchange(ref _state, StateShutdown);
        ShutdownRequested?.Invoke(this, EventArgs.Empty);
        context.Response = JsonRpcResponse.Success(id);
        return Task.CompletedTask;
    }

    private Task HandleExitCore(JsonRpcContext context)
    {
        Interlocked.Exchange(ref _state, StateExited);
        ExitRequested?.Invoke(this, EventArgs.Empty);
        _exitTcs.TrySetResult();
        return Task.CompletedTask;
    }

    private Task HandleCancelRequestCore(JsonRpcContext context)
    {
        var cancelParams = JsonRpcMessageHelpers.DeserializeParams<CancelParams>(context.Request.Params, JsonOptions);
        CancelRequest(ConvertId(cancelParams?.Id ?? default));
        return Task.CompletedTask;
    }

    private Task HandleSetTraceCore(JsonRpcContext context)
    {
        var setTraceParams = JsonRpcMessageHelpers.DeserializeParams<SetTraceParams>(context.Request.Params, JsonOptions);
        if (setTraceParams is not null)
            Trace = setTraceParams.Value;
        return Task.CompletedTask;
    }

    private static JsonRpcId ConvertId(ProgressToken token)
        => token switch
        {
            int i => i,
            string s => s,
            _ => JsonRpcId.Null
        };

    internal async Task<TResult?> SendRequestCoreAsync<TResult>(JsonRpcRequest request, CancellationToken cancellationToken)
    {
        if (!request.Id.HasValue)
            throw new InvalidOperationException("A request must have an id.");

        var id = request.Id.Value;

        var completion = new TaskCompletionSource<JsonRpcResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!_pendingRequests.TryAdd(id, completion))
            throw new InvalidOperationException($"A request with the id '{id}' is already pending.");

        PostRequest(request);

        JsonRpcResponse response;
        try
        {
            response = await AwaitWithCancellationAsync(completion.Task, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _pendingRequests.TryRemove(id, out _);
            CancelRequest(id);
            throw;
        }

        if (response.Error is { } error)
            throw new JsonRpcException((int)error.Code, error.Message, error.Data);

        var result = response.Result;
        if (result is null)
            return default;

        return DeserializeResult<TResult>(result.Value, JsonOptions.GetTypeInfo<TResult>());
    }

    internal static TResult? DeserializeResult<TResult>(JsonElement element, JsonTypeInfo<TResult> typeInfo)
    {
        if (typeof(TResult) == typeof(JsonElement))
            return (TResult)(object)element;

        return element.ValueKind == JsonValueKind.Null
            ? default
            : element.Deserialize(typeInfo);
    }

    internal Task SendProgressAsync(ProgressParams progress)
    {
        PostRequest(JsonRpcRequest.CreateNotification(LspMethods.Notification.Progress, JsonRpcMessageHelpers.ToParams(progress, JsonOptions)));
        return Task.CompletedTask;
    }

    internal JsonRpcId NextRequestId() => Interlocked.Increment(ref _nextRequestId);

    internal void PostRequest(JsonRpcRequest request)
        => PostMessage(JsonSerializer.SerializeToElement(request, JsonOptions.GetTypeInfo<JsonRpcRequest>()));

    private void PostMessage(JsonElement element)
        => MessageToSend?.Invoke(element.GetRawText());

    private async Task WaitForPendingTasksAsync()
    {
        var tasks = _pendingTasks.ToArray();

        if (tasks.Length > 0)
            await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    internal static async Task<T> AwaitWithCancellationAsync<T>(Task<T> task, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
            return await task.ConfigureAwait(false);

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));

        if (await Task.WhenAny(task, completion.Task).ConfigureAwait(false) == task)
            return await task.ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("Unreachable");
    }

    private void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
            {
                _shutdownCts.Dispose();
            }

            // TODO: 释放未托管的资源(未托管的对象)并重写终结器
            // TODO: 将大型字段设置为 null
            _disposedValue = true;
        }
    }

    // // TODO: 仅当“Dispose(bool disposing)”拥有用于释放未托管资源的代码时才替代终结器
    // ~LanguageServer()
    // {
    //     // 不要更改此代码。请将清理代码放入“Dispose(bool disposing)”方法中
    //     Dispose(disposing: false);
    // }

    public void Dispose() => Dispose(disposing: true);

}

/// <summary>
/// The event arguments of the <see cref="LanguageServer.TraceChanged"/> event.
/// </summary>
public sealed class TraceChangedEventArgs(TraceValue value) : EventArgs
{
    /// <summary>
    /// Gets the new trace setting, one of the values of <see cref="TraceValue"/>.
    /// </summary>
    public TraceValue Value { get; } = value;
}