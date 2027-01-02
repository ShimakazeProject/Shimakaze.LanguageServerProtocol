using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.JsonRPC.Model;

/// <summary>
/// An identifier established by the Client that MUST contain a String, Number, or NULL value if
/// included. Numbers SHOULD NOT contain fractional parts. The id with a <c>null</c> value is
/// represented by the default value, <see cref="Null"/>.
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

/// <summary>
/// Compares <see cref="JsonRpcId"/> values by their value, so that requests and cancellations with
/// the same id are correlated regardless of the case type.
/// </summary>
public sealed class JsonRpcIdEqualityComparer : IEqualityComparer<JsonRpcId>
{
    /// <summary>
    /// Gets the singleton instance of the equality comparer.
    /// </summary>
    public static JsonRpcIdEqualityComparer Instance => field ??= new();

    private JsonRpcIdEqualityComparer()
    {
    }

    /// <inheritdoc/>
    public bool Equals(JsonRpcId x, JsonRpcId y)
    {
        object? xValue = x.Value;
        object? yValue = y.Value;
        if (ReferenceEquals(xValue, yValue))
            return true;
        if (xValue is null || yValue is null)
            return false;

        return xValue switch
        {
            long l => yValue is long yl && l == yl,
            string s => yValue is string ys && string.Equals(s, ys, StringComparison.Ordinal),
            _ => false
        };
    }

    /// <inheritdoc/>
    public int GetHashCode(JsonRpcId id)
    {
        object? value = id.Value;
        if (value is null)
            return 0;

        return value switch
        {
            long l => l.GetHashCode(),
            string s => s.GetHashCode(),
            _ => value.GetHashCode()
        };
    }
}