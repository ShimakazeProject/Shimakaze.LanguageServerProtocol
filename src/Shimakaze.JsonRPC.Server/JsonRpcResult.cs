using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// An explicit result of a method handler that controls the response of a request instead
/// of returning a plain value. Return it from a delegate registered with
/// <see cref="JsonRpcServerEndpointExtensions.Add{TDelegate}"/>.
/// </summary>
public sealed class JsonRpcResult
{
    private readonly JsonRpcError? _error;
    private readonly JsonRpcResponse? _response;

    private JsonRpcResult(JsonRpcError error)
    {
        _error = error;
    }


    private JsonRpcResult(JsonRpcResponse response)
    {
        _response = response;
    }


    /// <summary>
    /// Creates a result that reports an error.
    /// </summary>
    /// <param name="code">The error code of the response.</param>
    /// <param name="message">A short description of the error, or <c>null</c> to use the standard message of the code.</param>
    /// <param name="data">Optional additional information about the error.</param>
    /// <returns>The created result.</returns>
    public static JsonRpcResult Error(JsonRpcErrorCode code, string? message = null, JsonElement? data = null)
        => new(JsonRpcError.FromCode(code, message, data));

    /// <summary>
    /// Creates a result that reports an error.
    /// </summary>
    /// <param name="error">The error object of the response.</param>
    /// <returns>The created result.</returns>
    public static JsonRpcResult Error(JsonRpcError error)
        => new(error);

    /// <summary>
    /// Creates a result with a raw response, giving full control over the reply.
    /// </summary>
    /// <param name="response">The response to use.</param>
    /// <returns>The created result.</returns>
    public static JsonRpcResult Raw(JsonRpcResponse response)
        => new(response);

    /// <summary>
    /// Produces the response of this result for the given id.
    /// </summary>
    /// <param name="id">The id of the request being answered.</param>
    /// <returns>The response.</returns>
    internal JsonRpcResponse ToResponse(JsonRpcId id) => _response ?? JsonRpcResponse.Failure(id, _error!);
}