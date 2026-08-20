using System.Text.Json;

namespace Shimakaze.JsonRPC.Server;

public interface IJsonRpcServerEndpointRouter
{
    internal IServiceProvider? Services { get; }
    internal JsonSerializerOptions JsonOptions { get; }

    IJsonRpcServerEndpointRouter Add(string method, JsonRpcHandler handler);
}
