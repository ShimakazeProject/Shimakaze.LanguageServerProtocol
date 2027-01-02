namespace Shimakaze.LanguageServerProtocol.Model.Generator;

/// <summary>
/// Information about a flattened structure, ready for emission.
/// </summary>
public sealed class StructureInfo
{
    /// <summary>
    /// Gets the C# name of the structure.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the raw documentation from the meta model.
    /// </summary>
    public string? Documentation { get; init; }

    /// <summary>
    /// Gets the LSP version in which the structure was introduced, if any.
    /// </summary>
    public string? Since { get; init; }

    /// <summary>
    /// Gets the LSP version in which the structure was deprecated, if any.
    /// </summary>
    public string? Deprecated { get; init; }

    /// <summary>
    /// Gets the flattened properties, including inherited ones.
    /// </summary>
    public List<PropertyInfo> Properties { get; } = [];
}

/// <summary>
/// A property of a <see cref="StructureInfo"/>, with the resolved C# type.
/// </summary>
public sealed class PropertyInfo
{
    /// <summary>
    /// Gets the property name as it appears in the meta model JSON.
    /// </summary>
    public required string JsonName { get; init; }

    /// <summary>
    /// Gets the C# property name used in generated code.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets or sets the resolved C# type of the property.
    /// </summary>
    public required string Type { get; set; }

    /// <summary>
    /// Gets a value indicating whether the property may be omitted from the JSON object.
    /// </summary>
    public bool Optional { get; init; }

    /// <summary>
    /// Gets the raw documentation from the meta model.
    /// </summary>
    public string? Documentation { get; init; }

    /// <summary>
    /// Gets the LSP version in which the property was introduced, if any.
    /// </summary>
    public string? Since { get; init; }

    /// <summary>
    /// Gets the LSP version in which the property was deprecated, if any.
    /// </summary>
    public string? Deprecated { get; init; }

    /// <summary>
    /// Gets the literal string value when the property type is a string literal, or <c>null</c>.
    /// </summary>
    public string? LiteralValue { get; init; }
}

/// <summary>
/// Information about a union type (C# 15 <c>union</c>), ready for emission.
/// </summary>
public sealed class UnionInfo
{
    /// <summary>
    /// Gets the C# name of the union.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the distinct C# case types of the union, in declaration order.
    /// </summary>
    public List<string> CaseTypes { get; } = [];

    /// <summary>
    /// Gets the raw documentation from the meta model.
    /// </summary>
    public string? Documentation { get; init; }

    /// <summary>
    /// Gets the LSP version in which the union was introduced, if any.
    /// </summary>
    public string? Since { get; init; }

    /// <summary>
    /// Gets the LSP version in which the union was deprecated, if any.
    /// </summary>
    public string? Deprecated { get; init; }

    /// <summary>
    /// Gets a value indicating whether the union represents the <c>LSPAny</c> type.
    /// </summary>
    public bool IsLspAny { get; init; }

    /// <summary>
    /// Whether the union should expose a <c>Null</c> static member ( <c>default</c>).
    /// </summary>
    public bool HasNullCase { get; set; }

    /// <summary>
    /// Scalar classification arms: (reader pattern fragment, C# type name).
    /// </summary>
    public List<(string Pattern, string Type)> Scalars { get; } = [];

    /// <summary>
    /// Array classification arms: (element C# type name).
    /// </summary>
    public List<string> Arrays { get; } = [];

    /// <summary>
    /// Kind-literal classification arms: (kind property, literal value, C# type name).
    /// </summary>
    public List<(string Property, string Literal, string Type)> KindCases { get; } = [];

    /// <summary>
    /// Kind-presence classification arms (nested unions whose cases all carry a kind literal):
    /// (kind property, C# type name).
    /// </summary>
    public List<(string Property, string Type)> KindPresentCases { get; } = [];

    /// <summary>
    /// Presence classification arms, checked in order: (property name, C# type name).
    /// </summary>
    public List<(string Property, string Type)> PresenceCases { get; } = [];

    /// <summary>
    /// Fallback C# type name for objects that match no other arm, or <c>null</c>.
    /// </summary>
    public string? DefaultObjectType { get; set; }
}