using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Shimakaze.Sdk.LanguageServer.Model.Generator;

/// <summary>
/// Information about a flattened structure, ready for emission.
/// </summary>
public sealed class StructureInfo
{
    public required string Name { get; init; }
    public string? Documentation { get; init; }
    public string? Since { get; init; }
    public string? Deprecated { get; init; }
    public List<PropertyInfo> Properties { get; } = [];
}

/// <summary>
/// A property of a <see cref="StructureInfo"/>, with the resolved C# type.
/// </summary>
public sealed class PropertyInfo
{
    public required string JsonName { get; init; }
    public required string Name { get; init; }
    public required string Type { get; set; }
    public required bool Optional { get; init; }
    public string? Documentation { get; init; }
    public string? Since { get; init; }
    public string? Deprecated { get; init; }
    public string? LiteralValue { get; init; }
}

/// <summary>
/// Information about a union type (C# 15 <c>union</c>), ready for emission.
/// </summary>
public sealed class UnionInfo
{
    public required string Name { get; init; }
    public List<string> CaseTypes { get; } = [];
    public string? Documentation { get; init; }
    public string? Since { get; init; }
    public string? Deprecated { get; init; }
    public bool IsLspAny { get; init; }

    /// <summary>Whether the union should expose a <c>Null</c> static member (<c>default</c>).</summary>
    public bool HasNullCase { get; set; }

    /// <summary>Scalar classification arms: (reader pattern fragment, C# type name).</summary>
    public List<(string Pattern, string Type)> Scalars { get; } = [];

    /// <summary>Array classification arms: (element C# type name).</summary>
    public List<string> Arrays { get; } = [];

    /// <summary>Kind-literal classification arms: (kind property, literal value, C# type name).</summary>
    public List<(string Property, string Literal, string Type)> KindCases { get; } = [];

    /// <summary>Kind-presence classification arms (nested unions whose cases all carry a kind literal): (kind property, C# type name).</summary>
    public List<(string Property, string Type)> KindPresentCases { get; } = [];

    /// <summary>Presence classification arms, checked in order: (property name, C# type name).</summary>
    public List<(string Property, string Type)> PresenceCases { get; } = [];

    /// <summary>Fallback C# type name for objects that match no other arm, or <c>null</c>.</summary>
    public string? DefaultObjectType { get; set; }
}

/// <summary>
/// Turns an LSP meta model into C# source files.
/// </summary>
public sealed class ModelGenerator
{
    private readonly MetaModel _meta;
    private readonly string _namespace;
    private readonly HashSet<string> _typeNames = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, StructureDef> _structures = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, EnumDef> _enumerations = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, TypeAliasDef> _aliases = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, StructureInfo> _flattened = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, UnionInfo> _unions = [with(StringComparer.Ordinal)];
    private readonly List<UnionInfo> _unionOrder = [];
    private readonly List<string> _structureOrder = [];
    private readonly List<string> _enumOrder = [];
    private readonly Dictionary<string, Dictionary<string, TypeRef>> _propertyTypes = [with(StringComparer.Ordinal)];

    private const string EmptyObject = "EmptyObject";

    /// <summary>Gets the number of union types produced by the generation.</summary>
    public int UnionCount => _unions.Count;

    /// <summary>
    /// Creates a generator.
    /// </summary>
    /// <param name="meta">The parsed meta model.</param>
    /// <param name="ns">The namespace used for generated code.</param>
    public ModelGenerator(MetaModel meta, string ns)
    {
        _meta = meta;
        _namespace = ns;
        foreach (var s in meta.Structures)
        {
            _structures[s.Name] = s;
            _structureOrder.Add(s.Name);
            if (!s.Name.StartsWith('_'))
            {
                _typeNames.Add(s.Name);
            }
        }
        foreach (var e in meta.Enumerations)
        {
            _enumerations[e.Name] = e;
            _enumOrder.Add(e.Name);
            _typeNames.Add(e.Name);
        }
        foreach (var a in meta.TypeAliases)
        {
            _aliases[a.Name] = a;
        }
    }

    /// <summary>
    /// Runs the generation.
    /// </summary>
    /// <returns>The generated files (file name 鈫?content).</returns>
    public Dictionary<string, string> Generate()
    {
        foreach (var s in _meta.Structures)
        {
            Flatten(s.Name);
        }

        RegisterAliasUnions();
        RegisterPropertyUnions();
        ResolvePropertyTypes();

        foreach (var u in _unionOrder)
        {
            ComputeClassifier(u);
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AddFile(files, EmitMethods());
        AddFile(files, EmitContext());

        var byCategory = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        static void Append(StringBuilder sb, string type) => sb.Append(type).Append("\n\n");

        foreach (string name in _structureOrder)
        {
            var si = _flattened[name];
            if (!ShouldEmitStructure(name))
            {
                continue;
            }
            Append(GetBucket(byCategory, Categorize(name)), EmitStructure(si));
        }
        foreach (string name in _enumOrder)
        {
            Append(GetBucket(byCategory, Categorize(name)), EmitEnum(_enumerations[name]));
        }
        foreach (var u in _unionOrder)
        {
            Append(GetBucket(byCategory, Categorize(u.Name)), EmitUnion(u));
        }
        Append(GetBucket(byCategory, "General"), EmitEmptyObject().Content);
        Append(GetBucket(byCategory, "General"), EmitUintPair().Content);

        foreach (var (category, sb) in byCategory)
        {
            AddFile(files, EmitFile(category, sb.ToString()));
        }
        return files;
    }

    private static void AddFile(Dictionary<string, string> files, (string Name, string Content) file) => files[file.Name] = file.Content;

    private static StringBuilder GetBucket(Dictionary<string, StringBuilder> buckets, string category)
    {
        if (!buckets.TryGetValue(category, out var sb))
        {
            buckets[category] = sb = new StringBuilder();
        }
        return sb;
    }

    /// <summary>
    /// Collects the properties of a structure including inherited ones
    /// (mixins first, then extends, then own properties; own properties win on duplicates).
    /// Results are cached, so this method may be called recursively and in any order.
    /// </summary>
    private StructureInfo Flatten(string name)
    {
        if (_flattened.TryGetValue(name, out var cached))
        {
            return cached;
        }
        var def = _structures[name];
        var info = new StructureInfo
        {
            Name = def.Name,
            Documentation = def.Documentation,
            Since = def.Since,
            Deprecated = def.Deprecated,
        };
        _flattened[name] = info;
        var byName = new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);
        foreach (var mixin in def.Mixins)
        {
            Debug.Assert(mixin.Name is not null);
            Merge(mixin.Name);
        }
        foreach (var ext in def.Extends)
        {
            Debug.Assert(ext.Name is not null);
            Merge(ext.Name);
        }
        foreach (var p in def.Properties)
        {
            byName[p.Name] = new PropertyInfo
            {
                JsonName = p.Name,
                Name = GetPropertyName(def.Name, p.Name),
                Type = string.Empty,
                Optional = p.Optional,
                Documentation = p.Documentation,
                Since = p.Since,
                Deprecated = p.Deprecated,
                LiteralValue = p.Type is { Kind: "stringLiteral" } ? p.Type.GetLiteralString() : null,
            };
            Debug.Assert(p.Type is not null);
            GetOwnTypes(def.Name)[p.Name] = p.Type;
        }
        info.Properties.AddRange(byName.Values);
        return info;

        void Merge(string baseName)
        {
            if (!_structures.ContainsKey(baseName))
            {
                throw new InvalidOperationException($"Structure '{def.Name}' references unknown base '{baseName}'.");
            }
            foreach (var p in Flatten(baseName).Properties)
            {
                byName[p.JsonName] = p;
            }
        }
    }

    private bool ShouldEmitStructure(string name) => !name.StartsWith('_');

    private Dictionary<string, TypeRef> GetOwnTypes(string structureName)
    {
        if (!_propertyTypes.TryGetValue(structureName, out var dict))
        {
            _propertyTypes[structureName] = dict = [with(StringComparer.Ordinal)];
        }
        return dict;
    }

    /// <summary>
    /// Resolves the C# type of every flattened property.
    /// Inherited properties are resolved by their declaring structure (the same
    /// <see cref="PropertyInfo"/> instance is shared with the base), own properties win.
    /// </summary>
    private void ResolvePropertyTypes()
    {
        foreach (string name in _structureOrder)
        {
            var si = _flattened[name];
            var own = GetOwnTypes(name);
            foreach (var p in si.Properties)
            {
                if (p.Type.Length == 0 && own.TryGetValue(p.JsonName, out var t))
                {
                    p.Type = ResolveType(t, $"{name}.{p.JsonName}");
                }
            }
        }
    }

    /// <summary>
    /// Resolves a meta type reference to a C# type name.
    /// </summary>
    private string ResolveType(TypeRef t, string owner)
    {
        switch (t.Kind)
        {
            case "base":
                return t.Name switch
                {
                    "string" or "DocumentUri" or "URI" or "Pattern" or "RegularExpressionEngineKind" or "ChangeAnnotationIdentifier" => "string",
                    "integer" => "int",
                    "uinteger" => "uint",
                    "decimal" => "double",
                    "boolean" => "bool",
                    _ => throw new InvalidOperationException($"Unknown base type '{t.Name}' in '{owner}'."),
                };
            case "reference":
                return ResolveReference(t.Name ?? string.Empty, owner);
            case "array":
                return $"List<{ResolveType(t.Element ?? throw new InvalidOperationException($"Array without element in '{owner}'."), owner)}>";
            case "map":
                return $"Dictionary<string, {ResolveType(t.GetMapValueType() ?? throw new InvalidOperationException($"Map without value type in '{owner}'."), owner)}>";
            case "or":
                return ResolveOr(t, owner);
            case "tuple":
                return "UintPair";
            case "stringLiteral":
                return "string";
            case "literal":
                return EmptyObject;
            default:
                throw new InvalidOperationException($"Unknown type kind '{t.Kind}' in '{owner}'.");
        }
    }

    private string ResolveReference(string name, string owner)
    {
        if (name == "LSPAny")
        {
            return "LSPAny";
        }
        if (name == "LSPObject")
        {
            return "Dictionary<string, JsonElement>";
        }
        if (name == "LSPArray")
        {
            return "List<JsonElement>";
        }
        if (_structures.ContainsKey(name))
        {
            return name;
        }
        if (_enumerations.TryGetValue(name, out var enumeration))
        {
            return enumeration.Type?.Name == "string" ? "string" : name;
        }
        if (_unions.ContainsKey(name))
        {
            return name;
        }
        if (_aliases.TryGetValue(name, out var alias))
        {
            if (alias.Type is null)
            {
                throw new InvalidOperationException($"Alias '{name}' has no type.");
            }
            if (alias.Type.Kind == "or")
            {
                return GetUnion(alias.Name, alias.Type, alias, owner).Name;
            }
            return ResolveType(alias.Type, $"{owner}.{name}");
        }
        throw new InvalidOperationException($"Unknown reference '{name}' in '{owner}'.");
    }

    /// <summary>
    /// Gets whether the given <c>or</c> type is a plain "single type | null" combination,
    /// which becomes a nullable type instead of a union.
    /// </summary>
    private static bool IsSingleNullable(TypeRef t)
    {
        var items = t.Items ?? [];
        var nonNull = items.Where(i => i.Kind != "base" || i.Name != "null").ToList();
        return nonNull.Count == 1 && items.Count > nonNull.Count;
    }

    /// <summary>
    /// Resolves an <c>or</c> type. A single non-null case with a null case becomes a nullable type,
    /// everything else becomes (or reuses) a union type.
    /// </summary>
    private string ResolveOr(TypeRef t, string owner)
    {
        var items = t.Items ?? throw new InvalidOperationException($"Or without items in '{owner}'.");
        var nonNull = items.Where(i => i.Kind != "base" || i.Name != "null").ToList();
        if (nonNull.Count == 0)
        {
            throw new InvalidOperationException($"Or without non-null cases in '{owner}'.");
        }
        if (IsSingleNullable(t))
        {
            return $"{ResolveType(nonNull[0], owner)}?";
        }
        return GetUnion(GetInlineUnionName(owner), t, null, owner).Name;
    }

    /// <summary>
    /// Registers unions declared by type aliases.
    /// </summary>
    private void RegisterAliasUnions()
    {
        foreach (var alias in _meta.TypeAliases)
        {
            if (alias.Type is { Kind: "or" } && !IsSingleNullable(alias.Type))
            {
                GetUnion(alias.Name, alias.Type, alias, alias.Name);
            }
        }
    }

    /// <summary>
    /// Registers unions declared inline by structure properties.
    /// </summary>
    private void RegisterPropertyUnions()
    {
        foreach (var s in _meta.Structures)
        {
            foreach (var p in s.Properties)
            {
                if (p.Type is { Kind: "or" } && !IsSingleNullable(p.Type))
                {
                    GetUnion(GetInlineUnionName($"{s.Name}.{p.Name}"), p.Type, null, $"{s.Name}.{p.Name}");
                }
            }
        }
    }

    /// <summary>
    /// Gets or creates the union for the given meta type.
    /// </summary>
    private UnionInfo GetUnion(string name, TypeRef type, TypeAliasDef? alias, string owner)
    {
        if (_unions.TryGetValue(name, out var existing))
        {
            return existing;
        }
        if (_structures.ContainsKey(name) || _enumerations.ContainsKey(name))
        {
            throw new InvalidOperationException($"Union name '{name}' collides with an existing structure or enumeration.");
        }
        var info = new UnionInfo
        {
            Name = name,
            Documentation = alias?.Documentation,
            Since = alias?.Since,
            Deprecated = alias?.Deprecated,
            IsLspAny = name == "LSPAny",
            HasNullCase = name == "LSPAny",
        };
        _unions[name] = info;
        _typeNames.Add(name);
        _unionOrder.Add(info);
        foreach (var item in type.Items ?? [])
        {
            if (item.Kind == "base" && item.Name == "null")
            {
                continue;
            }
            string caseType = ResolveType(item, $"{owner}.{name}");
            if (!info.CaseTypes.Contains(caseType))
            {
                info.CaseTypes.Add(caseType);
            }
        }
        return info;
    }

    /// <summary>
    /// Computes the classifier arms of a union from its case types.
    /// </summary>
    private void ComputeClassifier(UnionInfo u)
    {
        if (u.IsLspAny)
        {
            u.Scalars.Add(("JsonTokenType.String", "string"));
            u.Scalars.Add(("JsonTokenType.Number when reader.TryGetInt32(out _)", "int"));
            u.Scalars.Add(("JsonTokenType.Number when reader.TryGetUInt32(out _)", "uint"));
            u.Scalars.Add(("JsonTokenType.Number", "double"));
            u.Scalars.Add(("JsonTokenType.True or JsonTokenType.False", "bool"));
            u.Arrays.Add("List<JsonElement>");
            u.DefaultObjectType = "Dictionary<string, JsonElement>";
            return;
        }

        var objectCases = new List<(string Type, bool IsNestedUnion)>();
        foreach (string caseType in u.CaseTypes)
        {
            if (IsPrimitiveType(caseType, out string? scalar))
            {
                u.Scalars.Add((scalar, caseType));
            }
            else if (caseType.StartsWith("List<", StringComparison.Ordinal))
            {
                u.Arrays.Add(caseType);
            }
            else if (caseType == "UintPair")
            {
                u.Arrays.Add(caseType);
            }
            else if (_unions.TryGetValue(caseType, out var nested))
            {
                objectCases.Add((caseType, true));
                foreach (var (pattern, _) in nested.Scalars)
                {
                    u.Scalars.Add((pattern, caseType));
                }
                foreach (string _ in nested.Arrays)
                {
                    u.Arrays.Add(caseType);
                }
            }
            else
            {
                objectCases.Add((caseType, false));
            }
        }

        if (objectCases.Count == 0)
        {
            return;
        }

        var remaining = new List<(string Type, bool IsNestedUnion)>();
        foreach (var (type, isNested) in objectCases)
        {
            if (isNested)
            {
                var nested = _unions[type];
                if (nested.KindCases.Count > 0)
                {
                    u.KindPresentCases.Add(("kind", type));
                }
                else
                {
                    remaining.Add((type, true));
                }
            }
            else if (TryGetKindLiteral(type, out string? literal))
            {
                u.KindCases.Add(("kind", literal, type));
            }
            else
            {
                remaining.Add((type, false));
            }
        }

        if (remaining.Count == 0)
        {
            return;
        }

        var requiredProps = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var usedProps = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (type, _) in remaining)
        {
            var props = GetRequiredProperties(type);
            requiredProps[type] = props;
            usedProps.UnionWith(props);
        }
        foreach (var (type, isNested) in remaining)
        {
            string? unique = requiredProps[type].FirstOrDefault(p => CountUsages(p, remaining, requiredProps) == 1);
            if (unique is not null)
            {
                u.PresenceCases.Add((unique, type));
            }
            else if (!isNested)
            {
                u.DefaultObjectType ??= type;
            }
        }
        if (remaining.Count == 1 && u.PresenceCases.Count == 0 && u.DefaultObjectType is null)
        {
            u.DefaultObjectType = remaining[0].Type;
        }
    }

    private static int CountUsages(string property, List<(string Type, bool IsNestedUnion)> remaining, Dictionary<string, HashSet<string>> requiredProps)
        => remaining.Count(r => requiredProps[r.Type].Contains(property));

    private HashSet<string> GetRequiredProperties(string type)
    {
        if (!_flattened.TryGetValue(type, out var info))
        {
            return [];
        }
        return info.Properties.Where(p => !p.Optional).Select(p => p.JsonName).ToHashSet(StringComparer.Ordinal);
    }

    private bool TryGetKindLiteral(string type, out string literal)
    {
        literal = string.Empty;
        if (!_flattened.TryGetValue(type, out var info))
        {
            return false;
        }
        var kind = info.Properties.FirstOrDefault(p => p.LiteralValue is not null);
        if (kind is null)
        {
            return false;
        }
        literal = kind.LiteralValue!;
        return true;
    }

    private bool IsPrimitiveType(string type, out string pattern)
    {
        pattern = string.Empty;
        switch (type)
        {
            case "bool":
                pattern = "JsonTokenType.True or JsonTokenType.False";
                return true;
            case "string":
                pattern = "JsonTokenType.String";
                return true;
            case "int":
                pattern = "JsonTokenType.Number when reader.TryGetInt32(out _)";
                return true;
            case "uint":
                pattern = "JsonTokenType.Number when reader.TryGetUInt32(out _)";
                return true;
            case "double":
                pattern = "JsonTokenType.Number";
                return true;
            default:
                if (_enumerations.ContainsKey(type))
                {
                    pattern = "JsonTokenType.Number";
                    return true;
                }
                return false;
        }
    }

    /// <summary>
    /// Maps a structure property or alias to the name of its union type.
    /// </summary>
    private static string GetInlineUnionName(string owner)
    {
        string[] parts = owner.Split('.');
        if (parts.Length == 2)
        {
            string structure = parts[0];
            string property = parts[1];
            if (structure == "CancelParams" && property == "id")
            {
                return "ProgressToken";
            }
            if (property == "documentation" || property == "tooltip" || (property == "message" && structure == "Diagnostic"))
            {
                return "Documentation";
            }
            if (structure == "CompletionItem" && property == "textEdit")
            {
                return "CompletionTextEdit";
            }
            if (structure == "WorkspaceEdit" && property == "documentChanges")
            {
                return "WorkspaceDocumentChange";
            }
            if (property == "notebook" && structure is "NotebookCellTextDocumentFilter" or "NotebookDocumentFilterWithNotebook" or "NotebookDocumentFilterWithCells")
            {
                return "NotebookFilter";
            }
            if (structure == "CompletionItemDefaults" && property == "editRange")
            {
                return "EditRange";
            }
            if (structure == "DidChangeConfigurationRegistrationOptions" && property == "section")
            {
                return "Section";
            }
            if (structure == "RelativePattern" && property == "baseUri")
            {
                return "BaseUri";
            }
            if (structure == "TextDocumentSyncOptions" && property == "save")
            {
                return "Save";
            }
            if (structure == "ServerCapabilities")
            {
                return ToPascalCase(property);
            }
            return $"{structure}{ToPascalCase(property)}";
        }
        throw new InvalidOperationException($"Cannot derive a union name for '{owner}'.");
    }

    // ============ Emission ============

    private (string Name, string Content) EmitFile(string category, string body)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine("//   Generated by Shimakaze.Sdk.LanguageServer.Model.Generator from the LSP meta model.");
        sb.AppendLine("//   Do not edit this file manually.");
        sb.AppendLine("// </auto-generated>");
        sb.AppendLine();
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System.Text.Json;");
        sb.AppendLine("using System.Text.Json.Serialization;");
        sb.AppendLine("using System.Text.Json.Serialization.Metadata;");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"namespace {_namespace};");
        sb.AppendLine();
        sb.Append(body.TrimEnd());
        sb.AppendLine();
        return ($"{category}.cs", sb.ToString());
    }

    private string EmitStructure(StructureInfo info)
    {
        var sb = new StringBuilder();
        EmitDocs(sb, info.Documentation);
        EmitAttributes(sb, info.Since, info.Deprecated);
        sb.AppendLine(CultureInfo.InvariantCulture, $"public record class {info.Name}");
        sb.AppendLine("{");
        foreach (var p in info.Properties)
        {
            EmitDocs(sb, p.Documentation);
            sb.AppendLine(CultureInfo.InvariantCulture, $"    [JsonPropertyName(\"{p.JsonName}\")]");
            if (p.Optional)
            {
                sb.AppendLine("    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]");
            }
            EmitAttributes(sb, p.Since, p.Deprecated, indent: "    ");
            string type = p.Optional && !p.Type.EndsWith('?') ? $"{p.Type}?" : p.Type;
            if (p.LiteralValue is not null)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    public string {p.Name} {{ get; init; }} = \"{p.LiteralValue}\";");
            }
            else if (!p.Optional && IsReferenceType(p.Type))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    public required {type} {p.Name} {{ get; init; }}");
            }
            else
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    public {type} {p.Name} {{ get; init; }}");
            }
            sb.AppendLine();
        }
        sb.AppendLine("}");
        return sb.ToString();
    }

    private bool IsReferenceType(string type)
    {
        if (type is "string" or "int" or "uint" or "double" or "bool")
        {
            return type == "string";
        }
        if (type.StartsWith("List<", StringComparison.Ordinal) || type.StartsWith("Dictionary<", StringComparison.Ordinal))
        {
            return true;
        }
        return type == "EmptyObject" || _structures.ContainsKey(type);
    }

    private string EmitEnum(EnumDef def)
    {
        var sb = new StringBuilder();
        EmitDocs(sb, def.Documentation);
        EmitAttributes(sb, def.Since, def.Deprecated);
        if (def.Type?.Name == "string")
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"public static class {def.Name}");
            sb.AppendLine("{");
            foreach (var v in def.Values)
            {
                EmitDocs(sb, v.Documentation);
                sb.AppendLine(CultureInfo.InvariantCulture, $"    public const string {ToPascalCase(v.Name)} = \"{v.Value?.GetString()}\";");
            }
            sb.AppendLine("}");
            return sb.ToString();
        }
        string underlying = def.Type?.Name == "integer" ? "int" : "uint";
        sb.AppendLine(CultureInfo.InvariantCulture, $"public enum {def.Name} : {underlying}");
        sb.AppendLine("{");
        foreach (var v in def.Values)
        {
            EmitDocs(sb, v.Documentation);
            string value = v.Value?.GetRawText() ?? "0";
            sb.AppendLine(CultureInfo.InvariantCulture, $"    {ToPascalCase(v.Name)} = {value},");
        }
        sb.AppendLine("}");
        return sb.ToString();
    }

    private string EmitUnion(UnionInfo u)
    {
        var sb = new StringBuilder();
        EmitDocs(sb, u.Documentation);
        EmitAttributes(sb, u.Since, u.Deprecated);
        sb.AppendLine(CultureInfo.InvariantCulture, $"[JsonUnion(TypeClassifier = typeof({u.Name}JsonTypeClassifier))]");
        sb.AppendLine(CultureInfo.InvariantCulture, $"public readonly union {u.Name}({string.Join(", ", u.CaseTypes)})");
        sb.AppendLine("{");
        if (u.HasNullCase)
        {
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// Gets the <c>null</c> value of the union.");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine(CultureInfo.InvariantCulture, $"    public static {u.Name} Null => default;");
            sb.AppendLine();
        }
        if (u.Scalars.Count > 0 && !u.IsLspAny)
        {
            sb.AppendLine("    /// <inheritdoc/>");
            sb.AppendLine("    public override string ToString() => Value switch");
            sb.AppendLine("    {");
            foreach (var (_, type) in u.Scalars)
            {
                string expr = type switch
                {
                    "int" => "int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)",
                    "uint" => "uint i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)",
                    "double" => "double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)",
                    "bool" => "bool b => b.ToString(System.Globalization.CultureInfo.InvariantCulture)",
                    "string" => "string s => s",
                    _ => $"{type} v => v.ToString()",
                };
                sb.AppendLine(CultureInfo.InvariantCulture, $"        {expr},");
            }
            sb.AppendLine("        _ => string.Empty");
            sb.AppendLine("    };");
        }
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine(CultureInfo.InvariantCulture, $"/// A JSON type classifier for disambiguating <see cref=\"{u.Name}\"/> case types.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine(CultureInfo.InvariantCulture, $"public sealed class {u.Name}JsonTypeClassifier : LspUnionJsonTypeClassifierFactory<{u.Name}>");
        sb.AppendLine("{");
        if (u.Scalars.Count > 0)
        {
            sb.AppendLine("    /// <inheritdoc/>");
            sb.AppendLine("    protected override Type? ClassifyScalar(ref Utf8JsonReader reader) => reader.TokenType switch");
            sb.AppendLine("    {");
            foreach (var (pattern, type) in u.Scalars)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"        {pattern} => typeof({type}),");
            }
            sb.AppendLine("        _ => null");
            sb.AppendLine("    };");
            sb.AppendLine();
        }
        if (u.Arrays.Count > 0)
        {
            sb.AppendLine("    /// <inheritdoc/>");
            sb.AppendLine(CultureInfo.InvariantCulture, $"    protected override Type? ClassifyArray(JsonElement element) => typeof({u.Arrays[0]});");
            sb.AppendLine();
        }
        if (u.KindCases.Count > 0 || u.KindPresentCases.Count > 0 || u.PresenceCases.Count > 0 || u.DefaultObjectType is not null)
        {
            sb.AppendLine("    /// <inheritdoc/>");
            sb.AppendLine("    protected override Type? ClassifyObject(LspJsonTypeClassifier element)");
            sb.AppendLine(CultureInfo.InvariantCulture, $"        => {BuildObjectChain(u)};");
            sb.AppendLine();
        }
        sb.AppendLine("}");
        return sb.ToString();
    }

    private string BuildObjectChain(UnionInfo u)
    {
        var items = new List<string>();
        foreach (var (kind, literal, type) in u.KindCases)
        {
            items.Add($"element.Is<{type}>(i => i.GetString(i => i.{GetCSharpPropertyName(type, kind)}) == \"{literal}\")");
        }
        foreach (var (kind, type) in u.KindPresentCases)
        {
            items.Add($"element.Is<{type}>(i => i.GetString(\"{kind}\") is not null)");
        }
        foreach (var (property, type) in u.PresenceCases)
        {
            items.Add($"element.Is<{type}>(i => i.HasProperty(i => i.{GetCSharpPropertyName(type, property)}))");
        }
        items.Add(u.DefaultObjectType is not null ? $"typeof({u.DefaultObjectType})" : "null");
        return string.Join("\n             ?? ", items);
    }

    private string GetCSharpPropertyName(string type, string jsonName)
    {
        if (_flattened.TryGetValue(type, out var info))
        {
            var property = info.Properties.FirstOrDefault(p => p.JsonName == jsonName);
            if (property is not null)
            {
                return property.Name;
            }
        }
        return GetPropertyName(type, jsonName);
    }

    private void EmitDocs(StringBuilder sb, string? documentation)
    {
        if (string.IsNullOrWhiteSpace(documentation))
        {
            return;
        }
        string text = Emitter.ToXmlDoc(documentation, name => _typeNames.Contains(name) ? name : null);
        sb.AppendLine("/// <summary>");
        foreach (string line in text.Split('\n'))
        {
            sb.Append(line.Length == 0 ? "///" : $"/// {line}");
            sb.AppendLine();
        }
        sb.AppendLine("/// </summary>");
    }

    private static void EmitAttributes(StringBuilder sb, string? since, string? deprecated, string indent = "")
    {
        if (since is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}[Since(\"{EscapeStringLiteral(since)}\")]");
        }
        if (deprecated is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}[Obsolete(\"{EscapeStringLiteral(deprecated)}\")]");
        }
    }

    private static string EscapeStringLiteral(string value)
        => value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");

    private static (string Name, string Content) EmitUintPair()
    {
        var sb = new StringBuilder();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// A pair of unsigned 32-bit integers, serialized as a two-element JSON array.");
        sb.AppendLine("/// Used for inclusive start and exclusive end offsets within a string.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("[JsonConverter(typeof(UintPairJsonConverter))]");
        sb.AppendLine("public readonly record struct UintPair(uint Start, uint End);");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// A JSON converter for <see cref=\"UintPair\"/>, reading and writing a two-element array.");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public sealed class UintPairJsonConverter : JsonConverter<UintPair>");
        sb.AppendLine("{");
        sb.AppendLine("    /// <inheritdoc/>");
        sb.AppendLine("    public override UintPair Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (reader.TokenType != JsonTokenType.StartArray)");
        sb.AppendLine("        {");
        sb.AppendLine("            throw new JsonException(\"Expected a two-element JSON array.\");");
        sb.AppendLine("        }");
        sb.AppendLine("        reader.Read();");
        sb.AppendLine("        if (!reader.TryGetUInt32(out var start))");
        sb.AppendLine("        {");
        sb.AppendLine("            throw new JsonException(\"Expected an unsigned integer.\");");
        sb.AppendLine("        }");
        sb.AppendLine("        reader.Read();");
        sb.AppendLine("        if (!reader.TryGetUInt32(out var end))");
        sb.AppendLine("        {");
        sb.AppendLine("            throw new JsonException(\"Expected an unsigned integer.\");");
        sb.AppendLine("        }");
        sb.AppendLine("        reader.Read();");
        sb.AppendLine("        if (reader.TokenType != JsonTokenType.EndArray)");
        sb.AppendLine("        {");
        sb.AppendLine("            throw new JsonException(\"Expected a two-element JSON array.\");");
        sb.AppendLine("        }");
        sb.AppendLine("        return new UintPair(start, end);");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    /// <inheritdoc/>");
        sb.AppendLine("    public override void Write(Utf8JsonWriter writer, UintPair value, JsonSerializerOptions options)");
        sb.AppendLine("    {");
        sb.AppendLine("        writer.WriteStartArray();");
        sb.AppendLine("        writer.WriteNumberValue(value.Start);");
        sb.AppendLine("        writer.WriteNumberValue(value.End);");
        sb.AppendLine("        writer.WriteEndArray();");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return ("General.cs", sb.ToString());
    }

    private static (string Name, string Content) EmitEmptyObject()
    {
        var sb = new StringBuilder();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// An empty JSON object (<c>{}</c>).");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public record class EmptyObject;");
        return ("General.cs", sb.ToString());
    }
    private (string Name, string Content) EmitMethods()
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"namespace {_namespace};");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// The method names of the LSP protocol (version 3.18).");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static class LspMethods");
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The method names of LSP requests.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static class Request");
        sb.AppendLine("    {");
        foreach (var r in _meta.Requests)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"        public const string {MethodConstantName(r.TypeName)} = \"{r.Method}\";");
        }
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// The method names of LSP notifications.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static class Notification");
        sb.AppendLine("    {");
        foreach (var n in _meta.Notifications)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"        public const string {MethodConstantName(n.TypeName)} = \"{n.Method}\";");
        }
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return ("LspMethods.cs", sb.ToString());
    }

    private static string MethodConstantName(string typeName)
    {
        string name = typeName.EndsWith("Request", StringComparison.Ordinal) ? typeName[..^"Request".Length] : typeName;
        name = name.EndsWith("Notification", StringComparison.Ordinal) ? name[..^"Notification".Length] : name;
        return name;
    }

    private (string Name, string Content) EmitContext()
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine("//   Generated by Shimakaze.Sdk.LanguageServer.Model.Generator from the LSP meta model.");
        sb.AppendLine("//   Do not edit this file manually.");
        sb.AppendLine("// </auto-generated>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System.Text.Json.Serialization;");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"namespace {_namespace};");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Source-generated JSON serialization context for all LSP types.");
        sb.AppendLine("/// Enables AOT-compatible JSON serialization.");
        sb.AppendLine("/// </summary>");
        var types = new List<string>();
        types.AddRange(_structureOrder.Where(ShouldEmitStructure));
        types.AddRange(_enumOrder.Where(n => _enumerations[n].Type?.Name != "string"));
        types.AddRange(_unionOrder.Select(u => u.Name));
        types.Add("UintPair");
        foreach (string type in types)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[JsonSerializable(typeof({type}))]");
            sb.AppendLine(CultureInfo.InvariantCulture, $"[JsonSerializable(typeof(List<{type}>))]");
        }
        sb.AppendLine("public sealed partial class LspJsonSerializerContext : JsonSerializerContext");
        sb.AppendLine("{");
        sb.AppendLine("}");
        return ("LspJsonSerializerContext.cs", sb.ToString());
    }

    private static string GetPropertyName(string structure, string jsonName)
    {
        if (structure == "Command" && jsonName == "command")
        {
            return "CommandText";
        }
        return ToPascalCase(jsonName);
    }

    private static string ToPascalCase(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static string Categorize(string name)
    {
        if (name is "LSPAny" or "LSPObject" or "LSPArray")
        {
            return "General";
        }
        if (name.StartsWith("Notebook", StringComparison.Ordinal))
        {
            return "Notebook";
        }
        if (name.StartsWith("WorkDoneProgress", StringComparison.Ordinal) || name.StartsWith("Progress", StringComparison.Ordinal))
        {
            return "Progress";
        }
        if (name.StartsWith("ShowMessage", StringComparison.Ordinal) || name.StartsWith("LogMessage", StringComparison.Ordinal) || name.StartsWith("ShowDocument", StringComparison.Ordinal) || name == "MessageType" || name == "MessageActionItem")
        {
            return "Window";
        }
        if (name.StartsWith("Initialize", StringComparison.Ordinal) || name.StartsWith("Initialized", StringComparison.Ordinal) || name.StartsWith("ClientInfo", StringComparison.Ordinal) || name.StartsWith("ServerInfo", StringComparison.Ordinal) || name.StartsWith("ServerCapabilities", StringComparison.Ordinal) || name.StartsWith("WorkspaceOptions", StringComparison.Ordinal) || name.StartsWith("ServerCompletionItemOptions", StringComparison.Ordinal) || name == "EmptyObject" || name.EndsWith("Provider", StringComparison.Ordinal))
        {
            return "General";
        }
        if (name.EndsWith("ClientCapabilities", StringComparison.Ordinal))
        {
            return "ClientCapabilities";
        }
        if (name.StartsWith("Completion", StringComparison.Ordinal) || name.StartsWith("InsertText", StringComparison.Ordinal) || name.StartsWith("ApplyKind", StringComparison.Ordinal) || name == "SelectedCompletionInfo" || name == "StringValue")
        {
            return "Completion";
        }
        if (name.StartsWith("Diagnostic", StringComparison.Ordinal) || name.StartsWith("PublishDiagnostics", StringComparison.Ordinal))
        {
            return "Diagnostics";
        }
        if (name.StartsWith("Workspace", StringComparison.Ordinal) || name.StartsWith("File", StringComparison.Ordinal) || name.StartsWith("Create", StringComparison.Ordinal) || name.StartsWith("RenameFile", StringComparison.Ordinal) || name.StartsWith("DeleteFile", StringComparison.Ordinal) || name.StartsWith("ResourceOperation", StringComparison.Ordinal) || name.StartsWith("ExecuteCommand", StringComparison.Ordinal) || name.StartsWith("ApplyWorkspaceEdit", StringComparison.Ordinal) || name.StartsWith("TextDocumentContent", StringComparison.Ordinal) || name.StartsWith("Configuration", StringComparison.Ordinal) || name.StartsWith("DidChangeWorkspaceFolders", StringComparison.Ordinal) || name.StartsWith("DidChangeConfiguration", StringComparison.Ordinal) || name.StartsWith("DidChangeWatchedFiles", StringComparison.Ordinal) || name.StartsWith("DidCreateFiles", StringComparison.Ordinal) || name.StartsWith("DidRenameFiles", StringComparison.Ordinal) || name.StartsWith("DidDeleteFiles", StringComparison.Ordinal) || name.StartsWith("WillCreateFiles", StringComparison.Ordinal) || name.StartsWith("WillRenameFiles", StringComparison.Ordinal) || name.StartsWith("WillDeleteFiles", StringComparison.Ordinal) || name == "Section" || name == "ChangeNotifications" || name == "TextDocumentContent")
        {
            return "Workspace";
        }
        if (name.Contains("TextDocument", StringComparison.Ordinal) || name.Contains("TextEdit", StringComparison.Ordinal) || name.Contains("TextChange", StringComparison.Ordinal) || name.StartsWith("Position", StringComparison.Ordinal) || name.StartsWith("Range", StringComparison.Ordinal) || name.StartsWith("Location", StringComparison.Ordinal) || name.StartsWith("GlobPattern", StringComparison.Ordinal) || name.Contains("Pattern", StringComparison.Ordinal))
        {
            return "TextDocument";
        }
        if (name.StartsWith("Symbol", StringComparison.Ordinal))
        {
            return "Symbols";
        }
        return "Features";
    }
}
