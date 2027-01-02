using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.JsonRPC.Model;

/// <summary>
/// When a rpc call encounters an error, the Response Object MUST contain the error member with a
/// value that is an Object with the following members.
/// </summary>
public record class JsonRpcError
{
    /// <summary>
    /// A Number that indicates the error type that occurred. This MUST be an integer.
    /// </summary>
    [JsonPropertyName("code")]
    public JsonRpcErrorCode Code { get; set; }

    /// <summary>
    /// A String providing a short description of the error. The message SHOULD be limited to a
    /// concise single sentence.
    /// </summary>
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// A Primitive or Structured value that contains additional information about the error. This
    /// may be omitted. The value of this member is defined by the Server (e.g. detailed error
    /// information, nested errors etc.).
    /// </summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Data { get; set; }

    /// <summary>
    /// Creates a <see cref="JsonRpcError"/> with a predefined <see cref="JsonRpcErrorCode"/>, using
    /// the standard message of the protocol when <paramref name="message"/> is <c>null</c>.
    /// </summary>
    /// <param name="code">The error type that occurred.</param>
    /// <param name="message">
    /// A short description of the error, or <c>null</c> to use the standard message.
    /// </param>
    /// <param name="data">Optional additional information about the error.</param>
    /// <returns>The created error object.</returns>
    public static JsonRpcError FromCode(JsonRpcErrorCode code, string? message = null, JsonElement? data = null) => new()
    {
        Code = code,
        Message = message ?? GetDefaultMessage(code) ?? string.Empty,
        Data = data,
    };

    /// <summary>
    /// Creates a <see cref="JsonRpcError"/> with a server-defined error code.
    /// </summary>
    /// <param name="code">
    /// The implementation-defined server-error code (from -32099 to -32000, or application defined).
    /// </param>
    /// <param name="message">A short description of the error.</param>
    /// <param name="data">Optional additional information about the error.</param>
    /// <returns>The created error object.</returns>
    public static JsonRpcError ServerError(int code, string message, JsonElement? data = null) => new()
    {
        Code = (JsonRpcErrorCode)code,
        Message = message,
        Data = data,
    };

    /// <summary>
    /// Gets the standard message of the protocol for the given error code.
    /// </summary>
    /// <param name="code">The predefined error code.</param>
    /// <returns>The standard message, or <c>null</c> if the code is not a predefined one.</returns>
    public static string? GetDefaultMessage(JsonRpcErrorCode code) => code switch
    {
        JsonRpcErrorCode.ParseError => "Parse error",
        JsonRpcErrorCode.InvalidRequest => "Invalid Request",
        JsonRpcErrorCode.MethodNotFound => "Method not found",
        JsonRpcErrorCode.InvalidParams => "Invalid params",
        JsonRpcErrorCode.InternalError => "Internal error",
        _ => null
    };
}