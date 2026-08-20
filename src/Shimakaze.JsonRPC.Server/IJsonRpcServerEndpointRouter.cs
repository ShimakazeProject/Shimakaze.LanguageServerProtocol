using System.Text.Json;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// A router of JSON-RPC methods: the target of method registration and the provider of the
/// services and serialization options used to create method handlers.
/// </summary>
public interface IJsonRpcServerEndpointRouter
{
    /// <summary>
    /// Gets the provider used to resolve services for method parameters, or
    /// <see langword="null"/> when no provider is configured.
    /// </summary>
    IServiceProvider? Services { get; }

    /// <summary>
    /// Gets the options used to serialize and deserialize method parameters and results.
    /// </summary>
    JsonSerializerOptions JsonOptions { get; }

    /// <summary>
    /// Registers, or replaces, the handler of a method.
    /// </summary>
    /// <param name="method">The name of the method to handle.</param>
    /// <param name="handler">The handler to invoke.</param>
    /// <returns>The router, to allow chaining.</returns>
    IJsonRpcServerEndpointRouter Add(string method, JsonRpcHandler handler);
}