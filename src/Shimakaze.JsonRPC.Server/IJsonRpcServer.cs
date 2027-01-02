using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// A JSON-RPC 2.0 server that dispatches messages to registered method handlers.
/// </summary>
public interface IJsonRpcServer : IJsonRpcServerEndpointRouter
{
    /// <summary>
    /// Dispatches a parsed JSON-RPC message.
    /// </summary>
    /// <param name="message">The parsed message.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The JSON to reply with, or <see langword="null"/> when no reply is required.</returns>
    ValueTask<JsonElement?> DispatchAsync(JsonElement message, CancellationToken cancellationToken = default);
}

/// <summary>
/// Extension methods for <see cref="IJsonRpcServer"/>.
/// </summary>
public static class IJsonRpcServerExtensions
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
                return SerializeResponse(JsonRpcResponse.Failure(JsonRpcId.Null, error));
            }

            return await server.DispatchAsync(message, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Serializes a response into a <see cref="JsonElement"/>.
        /// </summary>
        internal static JsonElement SerializeResponse(JsonRpcResponse response)
            => JsonSerializer.SerializeToElement(response, JsonRpcJsonSerializerContext.Default.JsonRpcResponse);

        /// <summary>
        /// Creates a failure response with a predefined error code and serializes it.
        /// </summary>
        internal static JsonElement? ErrorResponse(JsonRpcErrorCode code, string? message = null)
            => SerializeResponse(JsonRpcResponse.Failure(JsonRpcId.Null, JsonRpcError.FromCode(code, message)));
    }
}