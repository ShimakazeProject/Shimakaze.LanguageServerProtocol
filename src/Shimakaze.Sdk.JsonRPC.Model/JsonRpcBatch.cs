namespace Shimakaze.Sdk.JsonRPC.Model;

/// <summary>
/// To send several Request objects at the same time, the Client MAY send an Array filled with
/// Request objects (including Notifications). The Server should respond with an Array containing
/// the corresponding Response objects, after all of the batch Request objects have been processed.
/// </summary>
public sealed class JsonRpcBatch : List<JsonRpcRequest>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JsonRpcBatch"/> class.
    /// </summary>
    public JsonRpcBatch()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonRpcBatch"/> class with the specified requests.
    /// </summary>
    /// <param name="requests">The Request objects of the batch.</param>
    public JsonRpcBatch(IEnumerable<JsonRpcRequest> requests) : base(requests)
    {
    }
}
