using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.Sdk.JsonRPC.Model;

/// <summary>
/// A rpc call is represented by sending a Request object to a Server.
/// A Request object without an <c>id</c> member is a Notification, and no Response object
/// needs to be returned to the client for it.
/// </summary>
public record class JsonRpcRequest
{
    /// <summary>
    /// A String specifying the version of the JSON-RPC protocol. MUST be exactly "2.0".
    /// </summary>
    [JsonPropertyName("jsonrpc")]
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "System.Text.Json requires an instance property for serialization")]
    public string JsonRpc => JsonRpcProtocol.Version;

    /// <summary>
    /// A String containing the name of the method to be invoked. Method names that begin
    /// with the word <c>rpc</c> followed by a period character are reserved for rpc-internal
    /// methods and extensions and MUST NOT be used for anything else.
    /// </summary>
    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    /// <summary>
    /// A Structured value that holds the parameter values to be used during the invocation of
    /// the method. Either by-position through an Array or by-name through an Object.
    /// This member MAY be omitted.
    /// </summary>
    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Params { get; set; }

    /// <summary>
    /// An identifier established by the Client that MUST contain a String or Number.
    /// If it is not included it is assumed to be a notification.
    /// </summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonRpcId? Id { get; set; }

    /// <summary>
    /// Gets a value indicating whether this request is a Notification
    /// (a Request object without an <c>id</c> member).
    /// </summary>
    [JsonIgnore]
    public bool IsNotification => Id is null;

    /// <summary>
    /// Creates a <see cref="JsonRpcRequest"/> that expects a <see cref="JsonRpcResponse"/>.
    /// </summary>
    /// <param name="method">The name of the method to be invoked.</param>
    /// <param name="id">The identifier used to correlate the Response object.</param>
    /// <param name="params">The parameter values to be used during the invocation of the method.</param>
    /// <returns>The created request.</returns>
    public static JsonRpcRequest Create(string method, JsonRpcId id, JsonElement? @params = null) => new()
    {
        Method = method,
        Id = id,
        Params = @params,
    };

    /// <summary>
    /// Creates a Notification, a <see cref="JsonRpcRequest"/> without an <c>id</c> member.
    /// </summary>
    /// <param name="method">The name of the method to be invoked.</param>
    /// <param name="params">The parameter values to be used during the invocation of the method.</param>
    /// <returns>The created notification.</returns>
    public static JsonRpcRequest CreateNotification(string method, JsonElement? @params = null) => new()
    {
        Method = method,
        Params = @params,
    };
}
