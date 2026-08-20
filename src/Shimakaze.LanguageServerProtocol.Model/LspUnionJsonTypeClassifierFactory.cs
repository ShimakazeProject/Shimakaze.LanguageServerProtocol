using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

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

/// <summary>
/// Provides fluent, metadata-driven classification of a JSON object against the registered case types.
/// </summary>
public sealed class LspJsonTypeClassifier(JsonElement element, JsonSerializerOptions options)
{
    /// <summary>
    /// Gets the underlying JSON element.
    /// </summary>
    public JsonElement Element { get; } = element;

    /// <summary>
    /// Gets the <see cref="Type"/> of <typeparamref name="T"/> when the object matches the predicate,
    /// or <c>null</c> when it does not.
    /// </summary>
    /// <typeparam name="T">The case type to test.</typeparam>
    /// <param name="predicate">The predicate to evaluate against the JSON object.</param>
    /// <returns><c>typeof(T)</c> when the predicate matches, otherwise <c>null</c>.</returns>
    /// <exception cref="InvalidOperationException">The case type is not registered in the serializer options.</exception>
    public Type? Is<T>(Func<LspJsonTypeClassifier<T>, bool> predicate)
    {
        if (!options.TryGetTypeInfo<T>(out var typeInfo))
        {
            throw new InvalidOperationException(
                $"The case type '{typeof(T)}' is not registered in the provided JsonSerializerOptions. " +
                "Ensure the options are created from a JsonSerializerContext that includes the type, " +
                $"such as {nameof(LspJsonSerializerContext)}.");
        }
        return predicate(new LspJsonTypeClassifier<T>(Element, typeInfo)) ? typeInfo.Type : null;
    }
}

/// <summary>
/// A predicate view over a JSON object for a specific case type,
/// resolving property names from the type's JSON metadata.
/// </summary>
/// <typeparam name="T">The case type the predicate applies to.</typeparam>
public sealed class LspJsonTypeClassifier<T>(JsonElement element, JsonTypeInfo<T> typeInfo)
{
#pragma warning disable IDE0028
    private static readonly ConditionalWeakTable<JsonTypeInfo, Dictionary<string, string>> PropertyNameCache = new();
#pragma warning restore IDE0028

    /// <summary>
    /// Gets the underlying JSON element.
    /// </summary>
    public JsonElement Element { get; } = element;

    /// <summary>
    /// Gets whether the JSON object contains the property selected by <paramref name="propertySelector"/>.
    /// </summary>
    /// <param name="propertySelector">An expression selecting the property, e.g. <c>i => i.Kind</c>.</param>
    /// <returns><c>true</c> when the property is present.</returns>
    public bool HasProperty(Expression<Func<T, object?>> propertySelector)
        => Element.TryGetProperty(ResolveJsonName(propertySelector), out _);

    /// <summary>
    /// Gets whether the JSON object contains the property with the given JSON name.
    /// </summary>
    /// <param name="jsonPropertyName">The JSON property name.</param>
    /// <returns><c>true</c> when the property is present.</returns>
    public bool HasProperty(string jsonPropertyName)
        => Element.TryGetProperty(jsonPropertyName, out _);

    /// <summary>
    /// Gets the string value of the property selected by <paramref name="propertySelector"/>,
    /// or <c>null</c> when the property is absent or not a string.
    /// </summary>
    /// <param name="propertySelector">An expression selecting the property, e.g. <c>i => i.Kind</c>.</param>
    /// <returns>The string value, or <c>null</c>.</returns>
    public string? GetString(Expression<Func<T, object?>> propertySelector)
        => Element.TryGetProperty(ResolveJsonName(propertySelector), out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// Gets the string value of the property with the given JSON name,
    /// or <c>null</c> when the property is absent or not a string.
    /// </summary>
    /// <param name="jsonPropertyName">The JSON property name.</param>
    /// <returns>The string value, or <c>null</c>.</returns>
    public string? GetString(string jsonPropertyName)
        => Element.TryGetProperty(jsonPropertyName, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// Gets the boolean value of the property selected by <paramref name="propertySelector"/>,
    /// or <c>null</c> when the property is absent or not a boolean.
    /// </summary>
    /// <param name="propertySelector">An expression selecting the property, e.g. <c>i => i.Save</c>.</param>
    /// <returns>The boolean value, or <c>null</c>.</returns>
    public bool? GetBoolean(Expression<Func<T, object?>> propertySelector)
        => Element.TryGetProperty(ResolveJsonName(propertySelector), out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    /// <summary>
    /// Gets the boolean value of the property with the given JSON name,
    /// or <c>null</c> when the property is absent or not a boolean.
    /// </summary>
    /// <param name="jsonPropertyName">The JSON property name.</param>
    /// <returns>The boolean value, or <c>null</c>.</returns>
    public bool? GetBoolean(string jsonPropertyName)
        => Element.TryGetProperty(jsonPropertyName, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private string ResolveJsonName(Expression<Func<T, object?>> propertySelector)
    {
        var body = propertySelector.Body;
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary)
            body = unary.Operand;

        if (body is not MemberExpression { Member.Name: { Length: > 0 } memberName })
            throw new ArgumentException("The expression must be a member access expression.", nameof(propertySelector));

        return ResolveJsonName(memberName);
    }

    private string ResolveJsonName(string memberName)
    {
        var map = PropertyNameCache.GetValue(typeInfo, static info => BuildPropertyNameMap(info));
        if (!map.TryGetValue(memberName, out string? jsonName))
            throw new InvalidOperationException($"The property '{typeof(T).Name}.{memberName}' is not a serialized property of '{typeof(T)}'.");

        return jsonName;
    }

    private static Dictionary<string, string> BuildPropertyNameMap(JsonTypeInfo info)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in info.Properties)
        {
            string memberName = (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;
            map[memberName] = property.Name;
        }
        return map;
    }
}