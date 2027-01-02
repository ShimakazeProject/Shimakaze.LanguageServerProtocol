using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.General;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Helper methods that convert between JSON-RPC message payloads and LSP model types without
/// relying on reflection-based serialization.
/// </summary>
internal static class JsonRpcMessageHelpers
{
    /// <summary>
    /// Converts a strongly typed value to the <c>params</c> of a JSON-RPC message. Valid forms are
    /// a JSON object (by-name) or a JSON array (by-position); <see langword="null"/>, an undefined
    /// <see cref="JsonElement"/>, an explicit JSON <c>null</c>, and <see
    /// cref="JsonRpcParams.Omitted"/> are all treated consistently as an omitted <c>params</c>
    /// member and return <see langword="null"/>.
    /// </summary>
    /// <typeparam name="T">The CLR type of the parameter value.</typeparam>
    /// <param name="value">The parameter value to convert.</param>
    /// <param name="options">The JSON serialization options used to serialize the value.</param>
    /// <returns>
    /// The converted <see cref="JsonRpcParams"/>, or <see langword="null"/> when <c>params</c> is omitted.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown when the serialized value is not a JSON object, array, <c>null</c>, or undefined value.
    /// </exception>
    public static JsonRpcParams? ToParams<T>(T? value, JsonSerializerOptions options)
    {
        if (value is null)
            return null;

        if (value is JsonRpcParams parameters)
        {
            if (parameters.Value is null)
                return null;

            return parameters;
        }

        if (value is JsonElement element)
            return ToParamsCore(element, nameof(value));

        return ToParamsCore(JsonSerializer.SerializeToElement(value, options.GetTypeInfo<T>()), nameof(value));
    }

    /// <summary>
    /// Converts a serialized <see cref="JsonElement"/> to the <c>params</c> of a JSON-RPC message.
    /// Accepts <see cref="JsonValueKind.Object"/> (by-name), <see cref="JsonValueKind.Array"/>
    /// (by-position), and <see cref="JsonValueKind.Undefined"/> or <see cref="JsonValueKind.Null"/>
    /// (both return <see langword="null"/>); other JSON primitive values are not valid JSON-RPC 2.0
    /// parameters and throw <see cref="ArgumentException"/>.
    /// </summary>
    /// <param name="element">The JSON element to convert.</param>
    /// <returns>
    /// The converted <see cref="JsonRpcParams"/>, or <see langword="null"/> when the input is
    /// missing or explicit <c>null</c>.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="element"/> is an unstructured primitive such as a string,
    /// number, or boolean.
    /// </exception>
    public static JsonRpcParams? ToParams(JsonElement element)
        => ToParamsCore(element, nameof(element));

    /// <summary>
    /// Converts the <c>params</c> of a JSON-RPC message back into a <see cref="JsonElement"/>, or
    /// returns an undefined element ( <see cref="JsonValueKind.Undefined"/>) when <c>params</c> is
    /// <see langword="null"/> or <see cref="JsonRpcParams.Omitted"/>.
    /// </summary>
    /// <param name="parameters">The JSON-RPC parameter union.</param>
    /// <returns>
    /// The corresponding array or object <see cref="JsonElement"/>, or the default value when omitted.
    /// </returns>
    public static JsonElement ToElement(JsonRpcParams? parameters)
    {
        if (parameters is null)
            return default;

        return parameters.Value switch
        {
            JsonElement[] array => WriteArray(array),
            Dictionary<string, JsonElement> map => WriteObject(map),
            _ => default
        };
    }

    /// <summary>
    /// Deserializes the <c>params</c> of a JSON-RPC message into the specified type, or returns the
    /// default value of <typeparamref name="T"/> when the parameters are omitted, <see
    /// cref="JsonRpcParams.Omitted"/>, or explicit <c>null</c>.
    /// </summary>
    /// <typeparam name="T">The target type to deserialize into.</typeparam>
    /// <param name="parameters">The JSON-RPC parameter union.</param>
    /// <param name="options">The JSON serialization options used for deserialization.</param>
    /// <returns>
    /// The deserialized value, or the default value when parameters are omitted or <c>null</c>.
    /// </returns>
    public static T? DeserializeParams<T>(JsonRpcParams? parameters, JsonSerializerOptions options)
    {
        if (parameters is null)
            return default;

        var element = ToElement(parameters);
        return element.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => default,
            _ => element.Deserialize(options.GetTypeInfo<T>())
        };
    }

    /// <summary>
    /// Converts a value into an <see cref="LSPAny"/>, used as the <c>value</c> payload of a
    /// <c>$/progress</c> notification.
    /// </summary>
    /// <typeparam name="T">The CLR type of the source value.</typeparam>
    /// <param name="value">The source value to convert.</param>
    /// <param name="options">The JSON serialization options used for conversion.</param>
    /// <returns>
    /// The converted <see cref="LSPAny"/>, or the default value when <paramref name="value"/> is
    /// <see langword="null"/>.
    /// </returns>
    public static LSPAny ToLSPAny<T>(T? value, JsonSerializerOptions options)
    {
        if (value is null)
            return default;

        return JsonSerializer.SerializeToElement(value, options.GetTypeInfo<T>()).Deserialize(options.GetTypeInfo<LSPAny>());
    }

    private static JsonRpcParams? ToParamsCore(JsonElement element, string paramName)
        => element.ValueKind switch
        {
            JsonValueKind.Array => new JsonRpcParams(ToArray(element)),
            JsonValueKind.Object => new JsonRpcParams(ToMap(element)),
            JsonValueKind.Undefined or JsonValueKind.Null => default(JsonRpcParams?),
            _ => throw new ArgumentException(
                $"JSON-RPC params must be a JSON array, object, null, or undefined, but got '{element.ValueKind}'.",
                paramName)
        };

    private static JsonElement[] ToArray(JsonElement element)
    {
        using var enumerator = element.EnumerateArray();
        var result = new JsonElement[element.GetArrayLength()];
        int index = 0;
        while (enumerator.MoveNext())
            result[index++] = enumerator.Current;
        return result;
    }

    private static Dictionary<string, JsonElement> ToMap(JsonElement element)
    {
        Dictionary<string, JsonElement> result = [with(StringComparer.Ordinal)];
        using var enumerator = element.EnumerateObject();
        while (enumerator.MoveNext())
        {
            var property = enumerator.Current;
            result[property.Name] = property.Value;
        }
        return result;
    }

    private static JsonElement WriteArray(JsonElement[] array)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartArray();
            foreach (var element in array)
                element.WriteTo(writer);
            writer.WriteEndArray();
        }
        return JsonElement.Parse(stream.ToArray());
    }

    private static JsonElement WriteObject(Dictionary<string, JsonElement> map)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            foreach (var pair in map)
            {
                writer.WritePropertyName(pair.Key);
                pair.Value.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return JsonElement.Parse(stream.ToArray());
    }
}