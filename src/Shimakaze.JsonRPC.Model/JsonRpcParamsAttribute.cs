namespace Shimakaze.JsonRPC.Model;

/// <summary>
/// Marks a handler parameter to be deserialized from the entire JSON-RPC <c>params</c> payload
/// instead of binding individual properties or array elements by name or position.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class JsonRpcParamsAttribute : Attribute;
