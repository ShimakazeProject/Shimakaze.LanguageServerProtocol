using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.LanguageServerProtocol.Model;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Helper methods that convert between JSON-RPC message payloads and LSP model types,
/// without relying on reflection-based serialization.
/// </summary>
internal static class JsonRpcMessageHelpers
{
    /// <summary>
    /// Converts a value to the <c>params</c> of a JSON-RPC message. An object value becomes
    /// the by-name form, an array the by-position form, and <see langword="null"/> an omitted
    /// <c>params</c> member.
    /// </summary>
    public static JsonRpcParams? ToParams<T>(T? value, JsonSerializerOptions options)
    {
        if (value is null)
            return null;

        return ToParams(JsonSerializer.SerializeToElement(value, options.GetTypeInfo<T>()));
    }

    /// <summary>
    /// Converts a serialized value to the <c>params</c> of a JSON-RPC message.
    /// </summary>
    public static JsonRpcParams? ToParams(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.Array => new JsonRpcParams(ToArray(element)),
            JsonValueKind.Object => new JsonRpcParams(ToMap(element)),
            _ => default(JsonRpcParams?)
        };

    /// <summary>
    /// Converts the <c>params</c> of a JSON-RPC message back into a raw element, or an
    /// undefined element when the <c>params</c> member is omitted.
    /// </summary>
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
    /// Deserializes the <c>params</c> of a JSON-RPC message into a typed value, or returns
    /// the default when the <c>params</c> member is omitted.
    /// </summary>
    public static T? DeserializeParams<T>(JsonRpcParams? parameters, JsonSerializerOptions options)
    {
        if (parameters is null)
            return default;

        var element = ToElement(parameters);
        return element.ValueKind switch
        {
            JsonValueKind.Undefined => default,
            _ => element.Deserialize(options.GetTypeInfo<T>())
        };
    }

    /// <summary>
    /// Converts a value into an <see cref="LSPAny"/>, the union used as the <c>value</c> of a
    /// <c>$/progress</c> notification.
    /// </summary>
    public static LSPAny ToLSPAny<T>(T? value, JsonSerializerOptions options)
    {
        if (value is null)
            return default;

        return JsonSerializer.SerializeToElement(value, options.GetTypeInfo<T>()).Deserialize(options.GetTypeInfo<LSPAny>());
    }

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
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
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
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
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
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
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