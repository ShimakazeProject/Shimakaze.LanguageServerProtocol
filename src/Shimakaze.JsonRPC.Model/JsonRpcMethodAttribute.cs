namespace Shimakaze.JsonRPC.Model;

/// <summary>
/// Marks a method or delegate as a JSON-RPC method with the specified name.
/// </summary>
/// <param name="method">The name of the JSON-RPC method.</param>
[AttributeUsage(AttributeTargets.Delegate | AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class JsonRpcMethodAttribute(string method) : Attribute
{
    /// <summary>
    /// Gets the name of the JSON-RPC method.
    /// </summary>
    public string Method { get; } = method;
}