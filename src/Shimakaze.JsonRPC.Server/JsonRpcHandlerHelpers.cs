using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// Provides shared AOT-friendly helper methods for JSON-RPC handler parameter extraction,
/// serialization, deserialization, and error response creation.
/// </summary>
public static class JsonRpcHandlerHelpers
{
    /// <summary>
    /// Extracts positional, named, and raw <see cref="JsonElement"/> representations from
    /// <paramref name="rawParams"/> using <paramref name="jsonOptions"/>.
    /// </summary>
    /// <param name="rawParams">The JSON-RPC parameters payload.</param>
    /// <param name="jsonOptions">The serializer options used to materialize the raw element.</param>
    /// <param name="byPosition">The positional parameter elements, when present.</param>
    /// <param name="byName">The named parameter elements, when present.</param>
    /// <param name="rawElement">The materialized raw <see cref="JsonElement"/>, or <c>default</c> when omitted.</param>
    public static void ExtractParams(
        JsonRpcParams? rawParams,
        JsonSerializerOptions jsonOptions,
        out JsonElement[]? byPosition,
        out Dictionary<string, JsonElement>? byName,
        out JsonElement rawElement)
    {
        byPosition = rawParams?.Value as JsonElement[];
        byName = rawParams?.Value as Dictionary<string, JsonElement>;
        if (byPosition is not null)
            rawElement = JsonSerializer.SerializeToElement(byPosition, jsonOptions.GetTypeInfo<JsonElement[]>());
        else if (byName is not null)
            rawElement = JsonSerializer.SerializeToElement(byName, jsonOptions.GetTypeInfo<Dictionary<string, JsonElement>>());
        else
            rawElement = default;
    }

    /// <summary>
    /// Creates an internal error <see cref="JsonRpcResponse"/> for an unhandled exception.
    /// </summary>
    /// <param name="id">The identifier of the request that failed.</param>
    /// <param name="exception">The unhandled exception.</param>
    /// <returns>A failure response with <see cref="JsonRpcErrorCode.InternalError"/>.</returns>
    public static JsonRpcResponse CreateInternalError(JsonRpcId id, Exception exception)
        => JsonRpcResponse.Failure(id, JsonRpcError.FromCode(JsonRpcErrorCode.InternalError, exception.Message));

    /// <summary>
    /// Deserializes a <see cref="JsonElement"/> into <typeparamref name="T"/> using the
    /// <see cref="JsonTypeInfo{T}"/> resolved from <paramref name="jsonOptions"/>.
    /// </summary>
    /// <typeparam name="T">The target type.</typeparam>
    /// <param name="element">The JSON element to deserialize.</param>
    /// <param name="jsonOptions">The serializer options providing type metadata.</param>
    /// <returns>The deserialized value.</returns>
    public static T Deserialize<T>(JsonElement element, JsonSerializerOptions jsonOptions)
        => JsonSerializer.Deserialize(element, jsonOptions.GetTypeInfo<T>())!;

    /// <summary>
    /// Serializes a value of type <typeparamref name="T"/> into a <see cref="JsonElement"/> using
    /// the <see cref="JsonTypeInfo{T}"/> resolved from <paramref name="jsonOptions"/>.
    /// </summary>
    /// <typeparam name="T">The source type.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <param name="jsonOptions">The serializer options providing type metadata.</param>
    /// <returns>The serialized <see cref="JsonElement"/>.</returns>
    public static JsonElement Serialize<T>(T value, JsonSerializerOptions jsonOptions)
        => JsonSerializer.SerializeToElement(value, jsonOptions.GetTypeInfo<T>());
}
