using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.Sdk.JsonRPC.Model;

/// <summary>
/// When a rpc call is made, the Server MUST reply with a Response, except for in the case of
/// Notifications. Either the <c>result</c> member or <c>error</c> member MUST be included,
/// but both members MUST NOT be included.
/// </summary>
public record class JsonRpcResponse
{
    /// <summary>
    /// A String specifying the version of the JSON-RPC protocol. MUST be exactly "2.0".
    /// </summary>
    [JsonPropertyName("jsonrpc")]
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "System.Text.Json requires an instance property for serialization")]
    public string JsonRpc => JsonRpcProtocol.Version;

    /// <summary>
    /// This member is REQUIRED on success. This member MUST NOT exist if there was an error
    /// invoking the method. The value of this member is determined by the method invoked on the Server.
    /// </summary>
    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Result { get; set; }

    /// <summary>
    /// This member is REQUIRED on error. This member MUST NOT exist if there was no error
    /// triggered during invocation. The value for this member MUST be an Object as defined in
    /// section 5.1 of the specification.
    /// </summary>
    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonRpcError? Error { get; set; }

    /// <summary>
    /// This member is REQUIRED. It MUST be the same as the value of the <c>id</c> member in the
    /// Request Object. If there was an error in detecting the id in the Request object
    /// (e.g. Parse error / Invalid Request), it MUST be Null.
    /// </summary>
    [JsonPropertyName("id")]
    public JsonRpcId Id { get; set; } = JsonRpcId.Null;

    /// <summary>
    /// Gets a value indicating whether this response reports an error.
    /// </summary>
    [JsonIgnore]
    public bool IsError => Error is not null;

    /// <summary>
    /// Creates a successful <see cref="JsonRpcResponse"/>.
    /// </summary>
    /// <param name="id">The same value as the <c>id</c> member in the Request Object.</param>
    /// <param name="result">The value determined by the method invoked on the Server.</param>
    /// <returns>The created response.</returns>
    public static JsonRpcResponse Success(JsonRpcId id, JsonElement? result = null) => new()
    {
        Id = id,
        Result = result,
    };

    /// <summary>
    /// Creates a <see cref="JsonRpcResponse"/> reporting an error.
    /// </summary>
    /// <param name="id">The same value as the <c>id</c> member in the Request Object.</param>
    /// <param name="error">The error that occurred while invoking the method.</param>
    /// <returns>The created response.</returns>
    public static JsonRpcResponse Failure(JsonRpcId id, JsonRpcError error) => new()
    {
        Id = id,
        Error = error,
    };
}
