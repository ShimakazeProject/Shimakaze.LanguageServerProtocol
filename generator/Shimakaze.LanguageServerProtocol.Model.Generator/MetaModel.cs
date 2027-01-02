using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shimakaze.LanguageServerProtocol.Model.Generator;

/// <summary>
/// The root of the LSP meta model document (see <c>https://microsoft.github.io/language-server-protocol/specifications/lsp/3.18/metaModel/metaModel.json</c>).
/// </summary>
internal sealed class MetaModel
{
    [JsonPropertyName("metaData")]
    public MetaModelData? MetaData { get; set; }

    [JsonPropertyName("structures")]
    public List<StructureDef> Structures { get; set; } = [];

    [JsonPropertyName("enumerations")]
    public List<EnumDef> Enumerations { get; set; } = [];

    [JsonPropertyName("typeAliases")]
    public List<TypeAliasDef> TypeAliases { get; set; } = [];

    [JsonPropertyName("requests")]
    public List<MessageDef> Requests { get; set; } = [];

    [JsonPropertyName("notifications")]
    public List<MessageDef> Notifications { get; set; } = [];
}

internal sealed class MetaModelData
{
    [JsonPropertyName("version")]
    public string? Version { get; set; }
}

/// <summary>
/// A structure of the meta model (maps to a C# <c>record class</c>).
/// </summary>
internal sealed class StructureDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("properties")]
    public List<PropertyDef> Properties { get; set; } = [];

    [JsonPropertyName("extends")]
    public List<TypeRef> Extends { get; set; } = [];

    [JsonPropertyName("mixins")]
    public List<TypeRef> Mixins { get; set; } = [];

    [JsonPropertyName("documentation")]
    public string? Documentation { get; set; }

    [JsonPropertyName("since")]
    public string? Since { get; set; }

    [JsonPropertyName("deprecated")]
    public string? Deprecated { get; set; }
}

/// <summary>
/// A property of a <see cref="StructureDef"/>.
/// </summary>
internal sealed class PropertyDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public TypeRef? Type { get; set; }

    [JsonPropertyName("optional")]
    public bool Optional { get; set; }

    [JsonPropertyName("documentation")]
    public string? Documentation { get; set; }

    [JsonPropertyName("since")]
    public string? Since { get; set; }

    [JsonPropertyName("deprecated")]
    public string? Deprecated { get; set; }
}

/// <summary>
/// A reference to a type of the meta model ( <c>base</c>, <c>reference</c>, <c>array</c>,
/// <c>map</c>, <c>or</c>, <c>tuple</c>, <c>stringLiteral</c> or <c>literal</c>).
/// </summary>
internal sealed class TypeRef
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>
    /// The JSON value of this reference. For <c>stringLiteral</c> kinds it is the literal string,
    /// for <c>map</c> kinds it is the value type reference.
    /// </summary>
    [JsonPropertyName("value")]
    public JsonElement? Value { get; set; }

    [JsonPropertyName("items")]
    public List<TypeRef>? Items { get; set; }

    [JsonPropertyName("element")]
    public TypeRef? Element { get; set; }

    [JsonPropertyName("key")]
    public TypeRef? Key { get; set; }

    /// <summary>
    /// Gets the literal string for <c>stringLiteral</c> kinds, or <c>null</c>.
    /// </summary>
    public string? GetLiteralString() => Value is { } v && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>
    /// Gets the value type reference for <c>map</c> kinds, or <c>null</c>.
    /// </summary>
    public TypeRef? GetMapValueType() => Value is { } v && v.ValueKind == JsonValueKind.Object ? v.Deserialize(MetaModelJsonContext.Default.TypeRef) : null;
}

/// <summary>
/// An enumeration of the meta model (maps to a C# <c>enum</c> for integer enums or a <c>static
/// class</c> with string constants otherwise).
/// </summary>
internal sealed class EnumDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public TypeRef? Type { get; set; }

    [JsonPropertyName("values")]
    public List<EnumValueDef> Values { get; set; } = [];

    [JsonPropertyName("documentation")]
    public string? Documentation { get; set; }

    [JsonPropertyName("since")]
    public string? Since { get; set; }

    [JsonPropertyName("deprecated")]
    public string? Deprecated { get; set; }
}

/// <summary>
/// A value of an <see cref="EnumDef"/>.
/// </summary>
internal sealed class EnumValueDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public JsonElement? Value { get; set; }

    [JsonPropertyName("documentation")]
    public string? Documentation { get; set; }

    [JsonPropertyName("since")]
    public string? Since { get; set; }

    [JsonPropertyName("deprecated")]
    public string? Deprecated { get; set; }
}

/// <summary>
/// A type alias of the meta model (maps to a C# <c>union</c> when the aliased type is a union, or
/// to the resolved type otherwise).
/// </summary>
internal sealed class TypeAliasDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public TypeRef? Type { get; set; }

    [JsonPropertyName("documentation")]
    public string? Documentation { get; set; }

    [JsonPropertyName("since")]
    public string? Since { get; set; }

    [JsonPropertyName("deprecated")]
    public string? Deprecated { get; set; }
}

/// <summary>
/// A request or notification of the meta model.
/// </summary>
internal sealed class MessageDef
{
    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("typeName")]
    public string TypeName { get; set; } = string.Empty;

    [JsonPropertyName("params")]
    public TypeRef? Params { get; set; }

    [JsonPropertyName("result")]
    public TypeRef? Result { get; set; }

    [JsonPropertyName("messageDirection")]
    public string? MessageDirection { get; set; }

    [JsonPropertyName("clientCapability")]
    public string? ClientCapability { get; set; }

    [JsonPropertyName("serverCapability")]
    public string? ServerCapability { get; set; }

    [JsonPropertyName("documentation")]
    public string? Documentation { get; set; }

    [JsonPropertyName("since")]
    public string? Since { get; set; }

    [JsonPropertyName("deprecated")]
    public string? Deprecated { get; set; }
}