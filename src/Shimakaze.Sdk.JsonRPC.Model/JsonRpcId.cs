using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.Sdk.JsonRPC.Model;

/// <summary>
/// An identifier established by the Client that MUST contain a String, Number, or NULL value if included.
/// Numbers SHOULD NOT contain fractional parts.
/// The id with a <c>null</c> value is represented by the default value, <see cref="Null"/>.
/// </summary>
[JsonUnion(TypeClassifier = typeof(JsonRpcIdJsonTypeClassifier))]
public readonly union JsonRpcId(long, string)
{
    /// <summary>
    /// Gets the id with a <c>null</c> value, as used by responses with an unknown id.
    /// </summary>
    public static JsonRpcId Null => default;

    /// <inheritdoc/>
    public override string ToString() => Value switch
    {
        long l => l.ToString(CultureInfo.InvariantCulture),
        string s => s,
        _ => string.Empty
    };
}

/// <summary>
/// A JSON type classifier for disambiguating <see cref="JsonRpcId"/> case types.
/// </summary>
public sealed class JsonRpcIdJsonTypeClassifier : JsonTypeClassifierFactory
{
    /// <inheritdoc/>
    public override bool CanClassify(JsonTypeClassifierContext context) => context.DeclaringType == typeof(JsonRpcId);

    /// <inheritdoc/>
    public override JsonTypeClassifier CreateJsonClassifier(JsonTypeClassifierContext context, JsonSerializerOptions options)
        => new((ref reader) =>
        {
            var clone = reader;
            return clone.TokenType switch
            {
                JsonTokenType.String => typeof(string),
                JsonTokenType.Number when clone.TryGetInt64(out _) => typeof(long),
                _ => null
            };
        });
}
