using System.Diagnostics;

namespace Shimakaze.LanguageServerProtocol.Model.Generator;

public sealed partial class Emitter
{
    /// <summary>
    /// Collects the properties of a structure including inherited ones (mixins first, then extends,
    /// then own properties; own properties win on duplicates). Results are cached, so this method
    /// may be called recursively and in any order.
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
    /// Resolves the C# type of every flattened property. Inherited properties are resolved by their
    /// declaring structure (the same <see cref="PropertyInfo"/> instance is shared with the base),
    /// own properties win.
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
    private string ResolveType(TypeRef t, string owner) => t.Kind switch
    {
        "base" => t.Name switch
        {
            "string" or "DocumentUri" or "URI" or "Pattern" or "RegularExpressionEngineKind" or "ChangeAnnotationIdentifier" => "string",
            "integer" => "int",
            "uinteger" => "uint",
            "decimal" => "double",
            "boolean" => "bool",
            _ => throw new InvalidOperationException($"Unknown base type '{t.Name}' in '{owner}'."),
        },
        "reference" => ResolveReference(t.Name ?? string.Empty, owner),
        "array" => $"List<{ResolveType(t.Element ?? throw new InvalidOperationException($"Array without element in '{owner}'."), owner)}>",
        "map" => $"Dictionary<string, {ResolveType(t.GetMapValueType() ?? throw new InvalidOperationException($"Map without value type in '{owner}'."), owner)}>",
        "or" => ResolveOr(t, owner),
        "tuple" => "UintPair",
        "stringLiteral" => "string",
        "literal" => EmptyObject,
        _ => throw new InvalidOperationException($"Unknown type kind '{t.Kind}' in '{owner}'."),
    };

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
        if (_enumerations.ContainsKey(name))
        {
            return name;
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
    /// Gets whether the given <c>or</c> type is a plain "single type | null" combination, which
    /// becomes a nullable type instead of a union.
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
    private UnionInfo GetUnion(string name, TypeRef type, TypeAliasDef? alias, string owner, MessageDef? resultOwner = null)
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
        if (resultOwner is not null)
        {
            _resultUnionOwners[name] = resultOwner;
        }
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
                if (_enumerations.TryGetValue(type, out var enumeration))
                {
                    pattern = enumeration.Type?.Name == "string" ? "JsonTokenType.String" : "JsonTokenType.Number";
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
}