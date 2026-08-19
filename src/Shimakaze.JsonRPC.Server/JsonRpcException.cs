using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// An exception thrown by a method handler to produce a JSON-RPC error response.
/// </summary>
/// <remarks>
/// Creates an exception with an implementation-defined server error code.
/// </remarks>
/// <param name="code">The error code, typically from -32099 to -32000.</param>
/// <param name="message">A short description of the error.</param>
/// <param name="data">Optional additional information about the error.</param>
public class JsonRpcException(int code, string message, JsonElement? data = null) : Exception(message)
{
    /// <summary>
    /// The JSON-RPC error code of the response.
    /// </summary>
    public int Code { get; } = code;

    /// <summary>
    /// Additional information attached to the <c>data</c> member of the error.
    /// </summary>
    public JsonElement? ErrorData { get; } = data;


    /// <summary>
    /// Creates an exception with a predefined JSON-RPC error code.
    /// </summary>
    /// <param name="code">The predefined error code.</param>
    /// <param name="message">A short description of the error.</param>
    /// <param name="data">Optional additional information about the error.</param>
    public JsonRpcException(JsonRpcErrorCode code, string message, JsonElement? data = null)
        : this((int)code, message, data)
    {
    }
}
