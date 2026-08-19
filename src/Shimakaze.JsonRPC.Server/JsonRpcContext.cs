using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// The context of a JSON-RPC method invocation, passed to a <see cref="JsonRpcHandler"/>.
/// The handler reads the request and sets <see cref="Response"/> to reply; requests that are
/// left unanswered are answered with an internal error by the server.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="JsonRpcContext"/> class.
/// </remarks>
/// <param name="request">The request being handled.</param>
/// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
public sealed class JsonRpcContext(JsonRpcRequest request, CancellationToken cancellationToken)
{
    /// <summary>
    /// Gets the request being handled. It is a notification when
    /// <see cref="JsonRpcRequest.IsNotification"/> is <see langword="true"/>, in which case
    /// the server ignores <see cref="Response"/>.
    /// </summary>
    public JsonRpcRequest Request { get; } = request;

    /// <summary>
    /// Gets or sets the response to the request. A handler of a request must set this to a
    /// success or failure response; a handler of a notification may leave it unset.
    /// </summary>
    public JsonRpcResponse? Response { get; set; }

    /// <summary>
    /// Gets the token to monitor for cancellation requests.
    /// </summary>
    public CancellationToken CancellationToken { get; } = cancellationToken;
}