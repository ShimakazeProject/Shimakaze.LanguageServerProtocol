using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.General;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// The core LSP language server facade. It is a <see cref="JsonRpcServer"/> that coordinates
/// lifecycle state, message dispatch, cancellation tracking, and handler registration while
/// delegating all collaborators through injectable interfaces.
/// </summary>
public sealed class LanguageServer : JsonRpcServer, IAsyncDisposable, IDisposable
{
    private readonly ILanguageServerLifecycle _lifecycle;
    private readonly ILanguageServerConnection _connection;
    private readonly IRequestCancellationTracker _cancellationTracker;
    private readonly IPendingTaskTracker _pendingTasks;
    private readonly ILanguageServerDispatcher _dispatcher;
    private readonly ILanguageServerRunner _runner;
    private readonly HashSet<string> _reservedMethods = [with(StringComparer.Ordinal)];

    /// <summary>
    /// Initializes a new instance of the <see cref="LanguageServer"/> class with injected services.
    /// </summary>
    /// <param name="options">The server options.</param>
    /// <param name="lifecycle">The lifecycle service.</param>
    /// <param name="connection">The connection service.</param>
    /// <param name="cancellationTracker">The request cancellation tracker.</param>
    /// <param name="pendingTasks">The pending task tracker.</param>
    /// <param name="dispatcher">The message dispatcher.</param>
    /// <param name="runner">The runner service.</param>
    public LanguageServer(
        LanguageServerOptions options,
        ILanguageServerLifecycle lifecycle,
        ILanguageServerConnection connection,
        IRequestCancellationTracker cancellationTracker,
        IPendingTaskTracker pendingTasks,
        ILanguageServerDispatcher dispatcher,
        ILanguageServerRunner runner)
    {
        Options = options;
        _lifecycle = lifecycle;
        _connection = connection;
        _cancellationTracker = cancellationTracker;
        _pendingTasks = pendingTasks;
        _dispatcher = dispatcher;
        _runner = runner;

        RegisterBuiltInHandlers();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LanguageServer"/> class with default service implementations.
    /// </summary>
    /// <param name="options">The server options, or <see langword="null"/> to use defaults.</param>
    public LanguageServer(LanguageServerOptions? options = null)
        : this(CreateDependencies(options))
    {
    }

    private LanguageServer(LanguageServerDependencies dependencies)
        : this(
            dependencies.Options,
            dependencies.Lifecycle,
            dependencies.Connection,
            dependencies.CancellationTracker,
            dependencies.PendingTasks,
            dependencies.Dispatcher,
            dependencies.Runner)
    {
    }

    /// <summary>
    /// Raised after the <c>initialize</c> request completes.
    /// </summary>
    public event EventHandler<InitializeCompletedEventArgs>? InitializeCompleted
    {
        add => _lifecycle.InitializeCompleted += value;
        remove => _lifecycle.InitializeCompleted -= value;
    }

    /// <summary>
    /// Raised after the client <c>initialized</c> notification is received.
    /// </summary>
    public event EventHandler<InitializedEventArgs>? Initialized
    {
        add => _lifecycle.Initialized += value;
        remove => _lifecycle.Initialized -= value;
    }

    /// <summary>
    /// Raised after the <c>shutdown</c> request has been processed.
    /// </summary>
    public event EventHandler? ShutdownRequested
    {
        add => _lifecycle.ShutdownRequested += value;
        remove => _lifecycle.ShutdownRequested -= value;
    }

    /// <summary>
    /// Raised after the <c>exit</c> notification is received.
    /// </summary>
    public event EventHandler? ExitRequested
    {
        add => _lifecycle.ExitRequested += value;
        remove => _lifecycle.ExitRequested -= value;
    }

    /// <summary>
    /// Raised after the active trace setting changes.
    /// </summary>
    public event EventHandler<TraceChangedEventArgs>? TraceChanged
    {
        add => _lifecycle.TraceChanged += value;
        remove => _lifecycle.TraceChanged -= value;
    }

    /// <summary>
    /// Raised when an inbound response does not match any pending outbound request.
    /// </summary>
    public event EventHandler<UnmatchedResponseEventArgs>? UnmatchedResponseReceived
    {
        add => _connection.UnmatchedResponseReceived += value;
        remove => _connection.UnmatchedResponseReceived -= value;
    }

    /// <summary>
    /// Gets the server options.
    /// </summary>
    public LanguageServerOptions Options { get; }

    /// <summary>
    /// Gets the JSON serializer options used by the server.
    /// </summary>
    public override JsonSerializerOptions JsonOptions
    {
        get => Options.JsonOptions;
        set => Options.JsonOptions = value;
    }

    /// <summary>
    /// Gets the current lifecycle state.
    /// </summary>
    public LanguageServerState State => _lifecycle.State;

    /// <summary>
    /// Gets the full initialize parameters, or <see langword="null"/> before initialization.
    /// </summary>
    public InitializeParams? InitializeParams => _lifecycle.InitializeParams;

    /// <summary>
    /// Gets the active trace setting.
    /// </summary>
    public TraceValue Trace => _lifecycle.Trace;

    /// <summary>
    /// Runs the server until exit, cancellation, or disposal.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the server stops and pending tasks finish.</returns>
    public Task RunAsync(CancellationToken cancellationToken = default)
        => _runner.RunAsync(cancellationToken);

    /// <summary>
    /// Waits until all currently tracked asynchronous server tasks have completed.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when no tracked task remains pending.</returns>
    public Task WaitForPendingTasksAsync(CancellationToken cancellationToken = default)
        => _pendingTasks.WaitForCompletionAsync(cancellationToken);

    /// <inheritdoc/>
    public override ValueTask<JsonElement?> DispatchAsync(JsonElement message, CancellationToken cancellationToken = default)
        => _dispatcher.DispatchAsync(message, DispatchBaseAsync, cancellationToken);

    /// <inheritdoc/>
    public override bool TryAdd(string method, JsonRpcHandler handler)
    {
        if (_reservedMethods.Contains(method))
            return false;

        return base.TryAdd(method, WrapHandler(handler));
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="method"/> is a framework-managed LSP protocol method.
    /// </exception>
    public override void AddOrUpdate(string method, JsonRpcHandler handler)
    {
        if (_reservedMethods.Contains(method))
            throw new InvalidOperationException($"The method '{method}' is managed by the language server and cannot be overwritten.");

        base.AddOrUpdate(method, WrapHandler(handler));
    }

    /// <inheritdoc/>
    public override bool Remove(string method)
    {
        if (_reservedMethods.Contains(method))
            return false;

        return base.Remove(method);
    }

    /// <summary>
    /// Sends a notification with typed parameters to the client.
    /// </summary>
    /// <typeparam name="T">The type of the notification parameters.</typeparam>
    /// <param name="method">The name of the method to invoke on the client.</param>
    /// <param name="parameters">The notification parameters.</param>
    public void SendNotification<T>(string method, T parameters)
        => _connection.SendNotification(method, parameters);

    /// <summary>
    /// Asynchronously sends a notification with typed parameters to the client.
    /// </summary>
    /// <typeparam name="T">The type of the notification parameters.</typeparam>
    /// <param name="method">The name of the method to invoke on the client.</param>
    /// <param name="parameters">The notification parameters.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A value task representing the asynchronous send operation.</returns>
    public ValueTask SendNotificationAsync<T>(string method, T parameters, CancellationToken cancellationToken = default)
        => _connection.SendNotificationAsync(method, parameters, cancellationToken);

    /// <summary>
    /// Sends a request with typed parameters to the client and awaits the response.
    /// </summary>
    /// <typeparam name="TResult">The expected result type.</typeparam>
    /// <typeparam name="TParams">The type of the request parameters.</typeparam>
    /// <param name="method">The name of the method to invoke on the client.</param>
    /// <param name="parameters">The request parameters.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The result, or the default value when the result is null.</returns>
    public Task<TResult?> SendRequestAsync<TResult, TParams>(string method, TParams parameters, CancellationToken cancellationToken = default)
        => _connection.SendRequestAsync<TResult, TParams>(method, parameters, cancellationToken);

    /// <inheritdoc/>
    public void Dispose()
        => _runner.Shutdown();

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
        => _runner.ShutdownAsync();

    private void RegisterBuiltInHandlers()
    {
        foreach (var pair in _dispatcher.GetBuiltInHandlers())
        {
            _reservedMethods.Add(pair.Key);
            base.TryAdd(pair.Key, pair.Value);
        }
    }

    private ValueTask<JsonElement?> DispatchBaseAsync(JsonElement message, CancellationToken cancellationToken)
        => base.DispatchAsync(message, cancellationToken);

    private JsonRpcHandler WrapHandler(JsonRpcHandler handler)
        => Options.SupportCancellation
            ? _cancellationTracker.WrapHandler(handler)
            : handler;

    [SuppressMessage("IDisposableAnalyzers", "IDISP001", Justification = "The created runner is owned by the returned LanguageServer instance and shut down by its Dispose/DisposeAsync methods.")]
    private static LanguageServerDependencies CreateDependencies(LanguageServerOptions? options)
    {
        options ??= new();
        DelegateMessageSender messageSender = new(options);
        PendingTaskTracker pendingTasks = new();
        RequestCancellationTracker cancellationTracker = new();
        LanguageServerLifecycle lifecycle = new(options);
        LanguageServerConnection connection = new(options, messageSender, lifecycle, pendingTasks);
        LanguageServerRunner runner = new(lifecycle, connection, cancellationTracker, pendingTasks);
        LanguageServerDispatcher dispatcher = new(options, lifecycle, cancellationTracker, connection, runner, pendingTasks);
        return new(options, lifecycle, connection, cancellationTracker, pendingTasks, dispatcher, runner);
    }

    private sealed record LanguageServerDependencies(
        LanguageServerOptions Options,
        ILanguageServerLifecycle Lifecycle,
        ILanguageServerConnection Connection,
        IRequestCancellationTracker CancellationTracker,
        IPendingTaskTracker PendingTasks,
        ILanguageServerDispatcher Dispatcher,
        ILanguageServerRunner Runner);
}