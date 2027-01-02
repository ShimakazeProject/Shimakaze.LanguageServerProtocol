using Shimakaze.JsonRPC.Model;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.General;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Provides data for the <see cref="ILanguageServerLifecycle.InitializeCompleted"/> event.
/// </summary>
/// <param name="initializeParams">The initialization parameters sent by the client.</param>
/// <param name="initializeResult">The initialization result returned by the server.</param>
public sealed class InitializeCompletedEventArgs(InitializeParams initializeParams, InitializeResult initializeResult) : EventArgs
{
    /// <summary>
    /// Gets the full initialization parameters received from the client.
    /// </summary>
    public InitializeParams InitializeParams { get; } = initializeParams;

    /// <summary>
    /// Gets the initialization result returned by the server.
    /// </summary>
    public InitializeResult InitializeResult { get; } = initializeResult;
}

/// <summary>
/// Provides data for the <see cref="ILanguageServerLifecycle.Initialized"/> event.
/// </summary>
/// <param name="initializeParams">The initialization parameters captured during <c>initialize</c>.</param>
/// <param name="initializedParams">The parameters sent with the <c>initialized</c> notification.</param>
public sealed class InitializedEventArgs(InitializeParams initializeParams, InitializedParams initializedParams) : EventArgs
{
    /// <summary>
    /// Gets the full initialization parameters received from the client.
    /// </summary>
    public InitializeParams InitializeParams { get; } = initializeParams;

    /// <summary>
    /// Gets the parameters sent with the client <c>initialized</c> notification.
    /// </summary>
    public InitializedParams InitializedParams { get; } = initializedParams;
}

/// <summary>
/// Provides data for the <see cref="ILanguageServerLifecycle.TraceChanged"/> event.
/// </summary>
/// <param name="value">The new trace setting.</param>
public sealed class TraceChangedEventArgs(TraceValue value) : EventArgs
{
    /// <summary>
    /// Gets the updated trace setting.
    /// </summary>
    public TraceValue Value { get; } = value;
}

/// <summary>
/// Provides data for the <see cref="ILanguageServerConnection.UnmatchedResponseReceived"/> event.
/// </summary>
/// <param name="response">The JSON-RPC response that did not match any pending outbound request.</param>
public sealed class UnmatchedResponseEventArgs(JsonRpcResponse response) : EventArgs
{
    /// <summary>
    /// Gets the unmatched JSON-RPC response.
    /// </summary>
    public JsonRpcResponse Response { get; } = response;
}