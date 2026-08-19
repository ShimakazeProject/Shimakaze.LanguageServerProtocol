using System.Text.Json.Serialization;

namespace Shimakaze.JsonRPC.Model;

/// <summary>
/// Source-generated JSON serialization context for all JSON-RPC types.
/// Enables AOT-compatible JSON serialization.
/// </summary>
[JsonSerializable(typeof(JsonRpcId))]
[JsonSerializable(typeof(JsonRpcParams))]
[JsonSerializable(typeof(JsonRpcErrorCode))]
[JsonSerializable(typeof(JsonRpcError))]
[JsonSerializable(typeof(JsonRpcRequest))]
[JsonSerializable(typeof(JsonRpcResponse))]
[JsonSerializable(typeof(JsonRpcBatch))]
[JsonSerializable(typeof(List<JsonRpcRequest>))]
[JsonSerializable(typeof(List<JsonRpcResponse>))]
public sealed partial class JsonRpcJsonSerializerContext : JsonSerializerContext
{
}
