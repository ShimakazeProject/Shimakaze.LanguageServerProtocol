using System.Text.Json;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// A JSON-RPC 2.0 server that dispatches messages to registered method handlers.
/// </summary>
public interface IJsonRpcServer : IJsonRpcServerEndpointRouter
{
    /// <summary>
    /// Dispatches a parsed JSON-RPC message.
    /// </summary>
    /// <param name="message">The parsed message.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The JSON to reply with, or <see langword="null"/> when no reply is required.</returns>
    ValueTask<JsonElement?> DispatchAsync(JsonElement message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers, or replaces, the handler of a method.
    /// </summary>
    /// <param name="method">The name of the method to handle.</param>
    /// <param name="handler">The handler to invoke.</param>
    /// <returns>The server, to allow chaining.</returns>
    new IJsonRpcServer Add(string method, JsonRpcHandler handler);

    /// <summary>
    /// Removes the handler of a method.
    /// </summary>
    /// <param name="method">The name of the method to remove.</param>
    /// <returns><see langword="true"/> when a handler was removed.</returns>
    bool Unregister(string method);
}