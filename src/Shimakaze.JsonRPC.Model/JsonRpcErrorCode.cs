namespace Shimakaze.JsonRPC.Model;

/// <summary>
/// Predefined error codes of the JSON-RPC 2.0 protocol.
/// </summary>
public enum JsonRpcErrorCode
{
    /// <summary>
    /// Invalid JSON was received by the server. An error occurred on the server while parsing the
    /// JSON text.
    /// </summary>
    ParseError = -32700,

    /// <summary>
    /// The JSON sent is not a valid Request object.
    /// </summary>
    InvalidRequest = -32600,

    /// <summary>
    /// The method does not exist / is not available.
    /// </summary>
    MethodNotFound = -32601,

    /// <summary>
    /// Invalid method parameter(s).
    /// </summary>
    InvalidParams = -32602,

    /// <summary>
    /// Internal JSON-RPC error.
    /// </summary>
    InternalError = -32603,

    /// <summary>
    /// The lowest code reserved for implementation-defined server-errors.
    /// </summary>
    ServerErrorMin = -32099,

    /// <summary>
    /// The highest code reserved for implementation-defined server-errors.
    /// </summary>
    ServerErrorMax = -32000,
}