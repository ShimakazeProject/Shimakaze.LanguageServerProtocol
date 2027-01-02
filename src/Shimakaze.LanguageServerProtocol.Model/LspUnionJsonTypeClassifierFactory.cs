using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.LanguageServerProtocol.Model;

/// <summary>
/// Base class for JSON type classifiers that disambiguate the case types of the union <typeparamref name="T"/>.
/// </summary>
/// <typeparam name="T">The union type being classified.</typeparam>
public abstract class LspUnionJsonTypeClassifierFactory<T> : JsonTypeClassifierFactory<T>
{
    /// <inheritdoc/>
    public override JsonTypeClassifier CreateJsonClassifier(JsonTypeClassifierContext context, JsonSerializerOptions options)
        => new((ref reader) =>
        {
            var clone = reader;
            return clone.TokenType switch
            {
                JsonTokenType.StartObject => ClassifyObject(new LspJsonTypeClassifier(ParseElement(ref clone), options)),
                JsonTokenType.StartArray => ClassifyArray(ParseElement(ref clone)),
                _ => ClassifyScalar(ref clone)
            };
        });

    private static JsonElement ParseElement(ref Utf8JsonReader reader)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Classifies a JSON object into one of the union's case types.
    /// </summary>
    /// <param name="element">The JSON object to classify.</param>
    /// <returns>The case type, or <c>null</c> when the object cannot be classified.</returns>
    protected virtual Type? ClassifyObject(LspJsonTypeClassifier element) => null;

    /// <summary>
    /// Classifies a JSON array into one of the union's case types.
    /// </summary>
    /// <param name="element">The JSON array to classify.</param>
    /// <returns>The case type, or <c>null</c> when the array cannot be classified.</returns>
    protected virtual Type? ClassifyArray(JsonElement element) => null;

    /// <summary>
    /// Classifies a JSON scalar (string, number or boolean) into one of the union's case types.
    /// </summary>
    /// <param name="reader">The reader positioned at the scalar value.</param>
    /// <returns>The case type, or <c>null</c> when the scalar cannot be classified.</returns>
    protected virtual Type? ClassifyScalar(ref Utf8JsonReader reader) => null;
}
