using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// Extension methods that register method handlers on a <see cref="JsonRpcServer"/>
/// from ordinary delegates, minimal-API style.
/// </summary>
public static class JsonRpcServerEndpointExtensions
{
    extension(IJsonRpcServer server)
    {
        /// <summary>
        /// Parses a JSON-RPC message and dispatches it.
        /// </summary>
        /// <param name="json">The JSON text of the message.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>The JSON to reply with, or <see langword="null"/> when no reply is required.</returns>
        public async ValueTask<JsonElement?> DispatchAsync(string json, CancellationToken cancellationToken = default)
        {
            JsonElement message;
            try
            {
                message = JsonElement.Parse(json);
            }
            catch (JsonException exception)
            {
                var error = JsonRpcError.FromCode(JsonRpcErrorCode.ParseError, data: JsonSerializer.SerializeToElement(exception.Message, JsonRpcJsonSerializerContext.Default.String));
                return server.SerializeResponse(JsonRpcResponse.Failure(JsonRpcId.Null, error));
            }

            return await server.DispatchAsync(message, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Serializes a response into a <see cref="JsonElement"/>.
        /// </summary>
        internal JsonElement SerializeResponse(JsonRpcResponse response)
            => JsonSerializer.SerializeToElement(response, server.JsonOptions.GetTypeInfo<JsonRpcResponse>());

        /// <summary>
        /// Creates a failure response with a predefined error code and serializes it.
        /// </summary>
        internal JsonElement? ErrorResponse(JsonRpcErrorCode code, string? message = null)
            => server.SerializeResponse(JsonRpcServer.Failure(JsonRpcId.Null, code, message));
    }

    extension(IJsonRpcServerEndpointRouter server)
    {
        /// <summary>
        /// Registers, or replaces, the handler of a method from a delegate.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Parameters of the delegate are bound from the <c>params</c> member of the request:
        /// by name when the params are an object, by position when they are an array. A parameter
        /// that is required but not present in the params (or not bound to a default value) makes
        /// the server answer with an <see cref="JsonRpcErrorCode.InvalidParams"/> error. A
        /// parameter declared with the <c>params</c> modifier receives the remaining elements of a
        /// positional params array.
        /// </para>
        /// <para>
        /// Parameters of the following types are not bound from the params but from the invocation:
        /// <see cref="JsonRpcContext"/>, <see cref="JsonRpcRequest"/>, <see cref="CancellationToken"/>
        /// and <see cref="IServiceProvider"/> are provided by the server, and a <see cref="JsonElement"/>
        /// parameter receives the raw <c>params</c> member (or an undefined element when it is omitted).
        /// </para>
        /// <para>
        /// When the server is configured with a service provider (see <see cref="JsonRpcServer.Services"/>),
        /// a parameter whose type is registered in the provider is resolved from it on every invocation
        /// instead of being bound from the params, which supports scoped services. The decision is made
        /// once, when the method is registered, by resolving the type from the provider; resolving may
        /// activate factories of the container. An <see cref="IServiceProvider"/> parameter always
        /// receives the provider of the server (or <see langword="null"/> when none is configured).
        /// </para>
        /// <para>
        /// The return value of the delegate becomes the <c>result</c> of the response: a
        /// <see cref="JsonRpcResponse"/> is used as the response directly, a <see cref="JsonRpcError"/>
        /// or <see cref="JsonRpcResult"/> produces an error response, and any other value is
        /// serialized to JSON. When the handler sets <see cref="JsonRpcContext.Response"/> itself,
        /// that response is used as-is. Handlers that produce no meaningful result (for example
        /// notification handlers) may return <see langword="void"/>; the server never replies to
        /// notifications.
        /// </para>
        /// </remarks>
        /// <param name="method">The name of the method to handle.</param>
        /// <param name="handler">The handler to invoke.</param>
        /// <returns>The server, to allow chaining.</returns>
        [RequiresUnreferencedCode("The delegate may be trimmed, and the parameters and return type may be trimmed.")]
        public IJsonRpcServerEndpointRouter Add(string method, Delegate handler)
            => server.Add(method, handler, handler.Method.ReturnType);

        /// <inheritdoc cref="Add(IJsonRpcServerEndpointRouter, string, Delegate)"/>
        public IJsonRpcServerEndpointRouter Add(string method, Delegate handler, [DynamicallyAccessedMembers(DelegateEndpoint.DynamicallyAccessedMemberType)] Type returnType)
            => server.Add(method, DelegateEndpoint.Create(handler, returnType, server.JsonOptions, server.Services));

        /// <inheritdoc cref="Add(IJsonRpcServerEndpointRouter, string, Delegate)"/>
        public IJsonRpcServerEndpointRouter Add<[DynamicallyAccessedMembers(DelegateEndpoint.DynamicallyAccessedMemberType)] TReturn>(string method, Delegate handler)
            => server.Add(method, handler, typeof(TReturn));

        public IJsonRpcServerEndpointRouter AddGroup(string prefix)
            => new JsonRpcServerEndpointGroup(server, prefix);
    }

}

file sealed class JsonRpcServerEndpointGroup(IJsonRpcServerEndpointRouter router, string prefix) : IJsonRpcServerEndpointRouter
{
    IServiceProvider? IJsonRpcServerEndpointRouter.Services => router.Services;
    JsonSerializerOptions IJsonRpcServerEndpointRouter.JsonOptions => router.JsonOptions;

    public JsonRpcServerEndpointGroup Add(string method, JsonRpcHandler handler)
    {
        bool trailingSlash = prefix.EndsWith('/');
        if (trailingSlash && method.StartsWith('/'))
            method = method[1..];
        else if (!trailingSlash && !method.StartsWith('/'))
            method = '/' + method;

        router.Add(prefix + method, handler);
        return this;
    }
    IJsonRpcServerEndpointRouter IJsonRpcServerEndpointRouter.Add(string method, JsonRpcHandler handler) => Add(method, handler);
}