using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.General;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Manages the LSP lifecycle state machine and handles <c>initialize</c>, <c>initialized</c>,
/// <c>shutdown</c>, <c>exit</c>, and <c>$/setTrace</c> messages.
/// </summary>
public interface ILanguageServerLifecycle
{
    /// <summary>
    /// Raised after the <c>initialize</c> request completes.
    /// </summary>
    event EventHandler<InitializeCompletedEventArgs>? InitializeCompleted;

    /// <summary>
    /// Raised after the client <c>initialized</c> notification is received.
    /// </summary>
    event EventHandler<InitializedEventArgs>? Initialized;

    /// <summary>
    /// Raised after the <c>shutdown</c> request has been processed.
    /// </summary>
    event EventHandler? ShutdownRequested;

    /// <summary>
    /// Raised after the <c>exit</c> notification is received.
    /// </summary>
    event EventHandler? ExitRequested;

    /// <summary>
    /// Raised after the active trace setting changes.
    /// </summary>
    event EventHandler<TraceChangedEventArgs>? TraceChanged;

    /// <summary>
    /// Gets the current lifecycle state.
    /// </summary>
    LanguageServerState State { get; }

    /// <summary>
    /// Gets the full initialize parameters captured during <c>initialize</c>, or <see langword="null"/> before initialization.
    /// </summary>
    InitializeParams? InitializeParams { get; }

    /// <summary>
    /// Gets or sets the active trace setting.
    /// </summary>
    TraceValue Trace { get; set; }

    /// <summary>
    /// Gets a value indicating whether the server has been disposed.
    /// </summary>
    bool IsDisposed { get; }

    /// <summary>
    /// Transitions the lifecycle to disposed and marks the server as exited.
    /// </summary>
    /// <returns><see langword="true"/> if this call performed the transition; <see langword="false"/> if already disposed.</returns>
    bool TryBeginDispose();

    /// <summary>
    /// Marks the lifecycle as exited.
    /// </summary>
    /// <returns><see langword="true"/> if the exit event should be raised; otherwise, <see langword="false"/>.</returns>
    bool MarkExited();

    /// <summary>
    /// Raises the <see cref="ExitRequested"/> event.
    /// </summary>
    void RaiseExitRequested();

    /// <summary>
    /// Validates whether the specified method is allowed in the current lifecycle state.
    /// </summary>
    /// <param name="method">The LSP method name.</param>
    /// <param name="id">The request identifier, or <see langword="null"/> for a notification.</param>
    /// <param name="errorResponse">The serialized error response when the method is rejected; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if the method is allowed; otherwise, <see langword="false"/>.</returns>
    bool TryValidateLifecycle(string method, JsonRpcId? id, out JsonElement? errorResponse);

    /// <summary>
    /// Handles the <c>initialize</c> request and builds the initialize result.
    /// </summary>
    /// <param name="context">The request context.</param>
    /// <returns>A task that completes when the request has been handled.</returns>
    Task HandleInitializeAsync(JsonRpcContext context);

    /// <summary>
    /// Handles the <c>initialized</c> notification and raises <see cref="Initialized"/>.
    /// </summary>
    /// <param name="context">The notification context.</param>
    /// <returns>A task that completes when the notification has been handled.</returns>
    Task HandleInitializedAsync(JsonRpcContext context);

    /// <summary>
    /// Handles the <c>shutdown</c> request and raises <see cref="ShutdownRequested"/>.
    /// </summary>
    /// <param name="context">The request context.</param>
    /// <returns>A task that completes when the request has been handled.</returns>
    Task HandleShutdownAsync(JsonRpcContext context);

    /// <summary>
    /// Handles the <c>$/setTrace</c> notification and updates <see cref="Trace"/>.
    /// </summary>
    /// <param name="context">The notification context.</param>
    /// <returns>A task that completes when the notification has been handled.</returns>
    Task HandleSetTraceAsync(JsonRpcContext context);

    /// <summary>
    /// Rolls the lifecycle back to <see cref="LanguageServerState.Uninitialized"/> after a failed <c>initialize</c> request.
    /// </summary>
    void RollbackInitializingState();
}

/// <summary>
/// Default thread-safe implementation of <see cref="ILanguageServerLifecycle"/>.
/// </summary>
/// <param name="options">The server options.</param>
public sealed class LanguageServerLifecycle(LanguageServerOptions options) : ILanguageServerLifecycle
{
    private readonly LanguageServerOptions _options = options;
    private readonly Lock _gate = new();
    private InitializeParams? _initializeParams;
    private int _state = (int)LanguageServerState.Uninitialized;
    private int _trace = (int)TraceValue.Off;
    private int _disposed;

    /// <inheritdoc/>
    public event EventHandler<InitializeCompletedEventArgs>? InitializeCompleted;

    /// <inheritdoc/>
    public event EventHandler<InitializedEventArgs>? Initialized;

    /// <inheritdoc/>
    public event EventHandler? ShutdownRequested;

    /// <inheritdoc/>
    public event EventHandler? ExitRequested;

    /// <inheritdoc/>
    public event EventHandler<TraceChangedEventArgs>? TraceChanged;

    /// <inheritdoc/>
    public LanguageServerState State => (LanguageServerState)Volatile.Read(ref _state);

    /// <inheritdoc/>
    public InitializeParams? InitializeParams => Volatile.Read(ref _initializeParams);

    /// <inheritdoc/>
    public TraceValue Trace
    {
        get => (TraceValue)Volatile.Read(ref _trace);
        set
        {
            if (Interlocked.Exchange(ref _trace, (int)value) == (int)value)
                return;

            TraceChanged?.Invoke(this, new TraceChangedEventArgs(value));
        }
    }

    /// <inheritdoc/>
    public bool IsDisposed => Volatile.Read(ref _disposed) is not 0;

    /// <inheritdoc/>
    public bool TryBeginDispose()
    {
        using (_gate.EnterScope())
        {
            if (Interlocked.Exchange(ref _disposed, 1) is not 0)
                return false;

            Volatile.Write(ref _state, (int)LanguageServerState.Exited);
            return true;
        }
    }

    /// <inheritdoc/>
    public bool MarkExited()
    {
        using (_gate.EnterScope())
        {
            bool shouldRaiseEvent = _state is not (int)LanguageServerState.Exited;
            Volatile.Write(ref _state, (int)LanguageServerState.Exited);
            return shouldRaiseEvent;
        }
    }

    /// <inheritdoc/>
    public void RaiseExitRequested() => ExitRequested?.Invoke(this, EventArgs.Empty);

    /// <inheritdoc/>
    public bool TryValidateLifecycle(string method, JsonRpcId? id, out JsonElement? errorResponse)
    {
        errorResponse = null;

        var state = State;
        if (state is LanguageServerState.Exited
            || IsDisposed)
        {
            errorResponse = id is null
                ? null
                : SerializeErrorResponse(id.Value, JsonRpcErrorCode.InvalidRequest, "The language server has exited and cannot process further requests.");
            return false;
        }

        if (!_options.HandleLifecycle)
            return true;

        switch (state)
        {
            case LanguageServerState.Uninitialized:
                if (id is not { } uninitializedRequestId)
                    return IsAllowedBeforeInitializeNotification(method);

                if (string.Equals(method, LspMethods.Request.Initialize, StringComparison.Ordinal))
                    return true;

                errorResponse = SerializeErrorResponse(uninitializedRequestId, (JsonRpcErrorCode)(int)ErrorCodes.ServerNotInitialized, "The server has not been initialized.");
                return false;

            case LanguageServerState.Initializing:
                if (id is not { } initializingRequestId)
                    return IsAllowedBeforeInitializeNotification(method);

                if (string.Equals(method, LspMethods.Request.Initialize, StringComparison.Ordinal))
                {
                    errorResponse = SerializeErrorResponse(initializingRequestId, JsonRpcErrorCode.InvalidRequest, "The server is currently initializing; duplicate initialize requests are not allowed.");
                    return false;
                }

                errorResponse = SerializeErrorResponse(initializingRequestId, (JsonRpcErrorCode)(int)ErrorCodes.ServerNotInitialized, "The server is initializing and is not yet ready.");
                return false;

            case LanguageServerState.InitializeCompleted:
                if (id is not { } initializeCompletedRequestId)
                    return IsAllowedBeforeClientInitializedNotification(method);

                if (string.Equals(method, LspMethods.Request.Shutdown, StringComparison.Ordinal))
                    return true;

                errorResponse = SerializeErrorResponse(
                    initializeCompletedRequestId,
                    JsonRpcErrorCode.InvalidRequest,
                    string.Equals(method, LspMethods.Request.Initialize, StringComparison.Ordinal)
                        ? "The server has already completed the initialize request; duplicate initialization is not allowed."
                        : "The server is awaiting the client initialized notification; only shutdown requests are currently allowed.");
                return false;

            case LanguageServerState.Initialized:
                if (id is not { } initializedRequestId)
                    return !string.Equals(method, LspMethods.Notification.Initialized, StringComparison.Ordinal);

                if (string.Equals(method, LspMethods.Request.Initialize, StringComparison.Ordinal))
                {
                    errorResponse = SerializeErrorResponse(initializedRequestId, JsonRpcErrorCode.InvalidRequest, "The server is already initialized; duplicate initialize requests are not allowed.");
                    return false;
                }

                return true;

            case LanguageServerState.Shutdown:
                if (id is not { } shutdownRequestId)
                {
                    return string.Equals(method, LspMethods.Notification.Exit, StringComparison.Ordinal)
                        || string.Equals(method, LspMethods.Notification.Cancel, StringComparison.Ordinal);
                }

                errorResponse = SerializeErrorResponse(shutdownRequestId, JsonRpcErrorCode.InvalidRequest, "The server is shutting down and no longer accepts new requests.");
                return false;

            default:
                errorResponse = id is null
                    ? null
                    : SerializeErrorResponse(id.Value, JsonRpcErrorCode.InvalidRequest, "The language server has exited and cannot process further requests.");
                return false;
        }
    }

    /// <inheritdoc/>
    public Task HandleInitializeAsync(JsonRpcContext context)
    {
        if (!context.Request.Id.HasValue)
            return Task.CompletedTask;

        var id = context.Request.Id.Value;

        using (_gate.EnterScope())
        {
            if (_state is not (int)LanguageServerState.Uninitialized)
            {
                context.Response = JsonRpcResponse.Failure(
                    id,
                    JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest, "The server has already initialized or is currently initializing; duplicate initialize requests are not allowed."));
                return Task.CompletedTask;
            }

            Volatile.Write(ref _state, (int)LanguageServerState.Initializing);
        }

        InitializeParams? initializeParams;
        try
        {
            if (context.Request.Params is null
                || context.Request.Params.Value.Value is null)
            {
                RollbackInitializingState();
                context.Response = JsonRpcResponse.Failure(
                    id,
                    JsonRpcError.FromCode(JsonRpcErrorCode.InvalidParams, "The initialize request is missing required parameters."));
                return Task.CompletedTask;
            }

            initializeParams = JsonRpcMessageHelpers.DeserializeParams<InitializeParams>(context.Request.Params, _options.JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            RollbackInitializingState();
            context.Response = JsonRpcResponse.Failure(
                id,
                JsonRpcError.FromCode(JsonRpcErrorCode.InvalidParams, $"Invalid initialize parameters: {ex.Message}"));
            return Task.CompletedTask;
        }

        if (initializeParams is null)
        {
            RollbackInitializingState();
            context.Response = JsonRpcResponse.Failure(
                id,
                JsonRpcError.FromCode(JsonRpcErrorCode.InvalidParams, "The initialize request parameters cannot be null."));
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

        JsonElement resultElement;
        try
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            resultElement = JsonSerializer.SerializeToElement(result, LspJsonSerializerContext.Default.InitializeResult);
        }
        catch
        {
            RollbackInitializingState();
            throw;
        }

        using (_gate.EnterScope())
        {
            if (_state is not (int)LanguageServerState.Initializing
                || IsDisposed)
            {
                context.Response = JsonRpcResponse.Failure(
                    id,
                    JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest, "The server state changed during initialization; the initialize request was not committed."));
                return Task.CompletedTask;
            }

            Volatile.Write(ref _initializeParams, initializeParams);
            Volatile.Write(ref _state, (int)LanguageServerState.InitializeCompleted);
        }

        context.Response = JsonRpcResponse.Success(id, resultElement);

        if (initializeParams.Trace is { } initialTrace)
            Trace = initialTrace;

        InitializeCompleted?.Invoke(this, new InitializeCompletedEventArgs(initializeParams, result));
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void RollbackInitializingState()
    {
        using (_gate.EnterScope())
        {
            if (_state is (int)LanguageServerState.Initializing)
                Volatile.Write(ref _state, (int)LanguageServerState.Uninitialized);
        }
    }

    /// <inheritdoc/>
    public Task HandleInitializedAsync(JsonRpcContext context)
    {
        InitializeParams? initializeParams;
        using (_gate.EnterScope())
        {
            if (_state is not (int)LanguageServerState.InitializeCompleted)
            {
                if (context.Request.Id.HasValue)
                {
                    context.Response = JsonRpcResponse.Failure(
                        context.Request.Id.Value,
                        JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest, "The initialized notification is not accepted in the current lifecycle state."));
                }

                return Task.CompletedTask;
            }

            initializeParams = _initializeParams;
            Volatile.Write(ref _state, (int)LanguageServerState.Initialized);
        }

        InitializedParams initializedParams;
        try
        {
            initializedParams = JsonRpcMessageHelpers.DeserializeParams<InitializedParams>(context.Request.Params, _options.JsonOptions)
                ?? new InitializedParams();
        }
        catch (JsonException)
        {
            initializedParams = new InitializedParams();
        }

        if (initializeParams is null)
            throw new InvalidOperationException("The initialize parameters were not captured before initialization completed.");

        Initialized?.Invoke(this, new InitializedEventArgs(initializeParams, initializedParams));
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task HandleShutdownAsync(JsonRpcContext context)
    {
        if (!context.Request.Id.HasValue)
            return Task.CompletedTask;

        var id = context.Request.Id.Value;

        using (_gate.EnterScope())
        {
            var currentState = (LanguageServerState)_state;
            if (currentState < LanguageServerState.InitializeCompleted)
            {
                context.Response = JsonRpcResponse.Failure(
                    id,
                    JsonRpcError.FromCode((JsonRpcErrorCode)(int)ErrorCodes.ServerNotInitialized, "The server has not been initialized and cannot handle shutdown."));
                return Task.CompletedTask;
            }

            if (currentState is LanguageServerState.Shutdown)
            {
                context.Response = JsonRpcResponse.Failure(
                    id,
                    JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest, "The server is already shutting down; duplicate shutdown requests are not allowed."));
                return Task.CompletedTask;
            }

            if (currentState is LanguageServerState.Exited)
            {
                context.Response = JsonRpcResponse.Failure(
                    id,
                    JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest, "The server has exited and cannot handle shutdown."));
                return Task.CompletedTask;
            }

            Volatile.Write(ref _state, (int)LanguageServerState.Shutdown);
        }

        context.Response = JsonRpcResponse.Success(id);
        ShutdownRequested?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task HandleSetTraceAsync(JsonRpcContext context)
    {
        SetTraceParams? setTraceParams;
        try
        {
            setTraceParams = JsonRpcMessageHelpers.DeserializeParams<SetTraceParams>(context.Request.Params, _options.JsonOptions);
        }
        catch (JsonException)
        {
            return Task.CompletedTask;
        }

        if (setTraceParams is not null)
            Trace = setTraceParams.Value;

        return Task.CompletedTask;
    }

    private static bool IsAllowedBeforeInitializeNotification(string method)
        => string.Equals(method, LspMethods.Notification.Exit, StringComparison.Ordinal)
            || string.Equals(method, LspMethods.Notification.Cancel, StringComparison.Ordinal)
            || string.Equals(method, LspMethods.Notification.SetTrace, StringComparison.Ordinal);

    private static bool IsAllowedBeforeClientInitializedNotification(string method)
        => string.Equals(method, LspMethods.Notification.Initialized, StringComparison.Ordinal)
            || string.Equals(method, LspMethods.Notification.Exit, StringComparison.Ordinal)
            || string.Equals(method, LspMethods.Notification.Cancel, StringComparison.Ordinal)
            || string.Equals(method, LspMethods.Notification.SetTrace, StringComparison.Ordinal)
            || string.Equals(method, LspMethods.Notification.Progress, StringComparison.Ordinal);

    internal static JsonElement SerializeErrorResponse(JsonRpcId id, JsonRpcErrorCode code, string? message = null)
        => JsonSerializer.SerializeToElement(
            JsonRpcResponse.Failure(id, JsonRpcError.FromCode(code, message)),
            JsonRpcJsonSerializerContext.Default.JsonRpcResponse);
}