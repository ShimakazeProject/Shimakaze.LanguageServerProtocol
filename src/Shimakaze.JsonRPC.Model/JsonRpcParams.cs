using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.JsonRPC.Model;

/// <summary>
/// A Structured value that holds the parameter values to be used during the invocation of
/// the method. Either by-position through an Array or by-name through an Object.
/// The default value represents an omitted <c>params</c> member.
/// </summary>
[JsonUnion(TypeClassifier = typeof(JsonRpcParamsJsonTypeClassifier))]
public readonly union JsonRpcParams(JsonElement[], Dictionary<string, JsonElement>)
{
    /// <summary>
    /// Gets the params value representing an omitted <c>params</c> member.
    /// </summary>
    public static JsonRpcParams Omitted => default;
}

/// <summary>
/// A JSON type classifier for disambiguating <see cref="JsonRpcParams"/> case types.
/// </summary>
public sealed class JsonRpcParamsJsonTypeClassifier : JsonTypeClassifierFactory
{
    /// <inheritdoc/>
    public override bool CanClassify(JsonTypeClassifierContext context) => context.DeclaringType == typeof(JsonRpcParams);

    /// <inheritdoc/>
    public override JsonTypeClassifier CreateJsonClassifier(JsonTypeClassifierContext context, JsonSerializerOptions options)
        => new((ref reader) =>
        {
            var clone = reader;
            return clone.TokenType switch
            {
                JsonTokenType.StartArray => typeof(JsonElement[]),
                JsonTokenType.StartObject => typeof(Dictionary<string, JsonElement>),
                _ => null
            };
        });
}