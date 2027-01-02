namespace Shimakaze.LanguageServerProtocol.Model.Generator;

public sealed partial class Emitter
{
    private void EmitStructure(TextWriter writer, StructureInfo info)
    {
        EmitDocs(writer, info.Documentation);
        EmitAttributes(writer, info.Since, info.Deprecated);
        EmitGeneratedCodeAttributes(writer);
        writer.WriteLine(FormattableString.Invariant($"public record class {info.Name}"));
        writer.WriteLine("{");
        foreach (var p in info.Properties)
        {
            EmitDocs(writer, p.Documentation);
            writer.WriteLine(FormattableString.Invariant($"    [JsonPropertyName(\"{p.JsonName}\")]"));
            if (p.Optional)
            {
                writer.WriteLine("    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]");
            }
            EmitAttributes(writer, p.Since, p.Deprecated, indent: "    ");
            string type = p.Optional && !p.Type.EndsWith('?') ? $"{p.Type}?" : p.Type;
            if (p.LiteralValue is not null)
            {
                writer.WriteLine(FormattableString.Invariant($"    public string {p.Name} {{ get; init; }} = \"{p.LiteralValue}\";"));
            }
            else if (!p.Optional && IsReferenceType(p.Type))
            {
                writer.WriteLine(FormattableString.Invariant($"    public required {type} {p.Name} {{ get; init; }}"));
            }
            else
            {
                writer.WriteLine(FormattableString.Invariant($"    public {type} {p.Name} {{ get; init; }}"));
            }
            writer.WriteLine();
        }
        writer.WriteLine("}");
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

    private void EmitEnum(TextWriter writer, EnumDef def)
    {
        EmitDocs(writer, def.Documentation);
        EmitAttributes(writer, def.Since, def.Deprecated);
        if (def.Type?.Name == "string")
        {
            writer.WriteLine(FormattableString.Invariant($"[JsonConverter(typeof(JsonStringEnumConverter<{def.Name}>))]"));
            EmitGeneratedCodeAttributes(writer, includeExcludeFromCodeCoverage: false);
            writer.WriteLine(FormattableString.Invariant($"public enum {def.Name}"));
            writer.WriteLine("{");
            foreach (var v in def.Values)
            {
                EmitDocs(writer, v.Documentation);
                writer.WriteLine(FormattableString.Invariant($"    [JsonStringEnumMemberName(\"{v.Value?.GetString()}\")]"));
                writer.WriteLine(FormattableString.Invariant($"    {ToPascalCase(v.Name)},"));
            }
            writer.WriteLine("}");
            return;
        }
        string underlying = def.Type?.Name == "integer" ? "int" : "uint";
        EmitGeneratedCodeAttributes(writer, includeExcludeFromCodeCoverage: false);
        writer.WriteLine(FormattableString.Invariant($"public enum {def.Name} : {underlying}"));
        writer.WriteLine("{");
        foreach (var v in def.Values)
        {
            EmitDocs(writer, v.Documentation);
            string value = v.Value?.GetRawText() ?? "0";
            writer.WriteLine(FormattableString.Invariant($"    {ToPascalCase(v.Name)} = {value},"));
        }
        writer.WriteLine("}");
    }

    private void EmitUnion(TextWriter writer, UnionInfo u)
    {
        EmitDocs(writer, u.Documentation);
        EmitAttributes(writer, u.Since, u.Deprecated);
        EmitGeneratedCodeAttributes(writer);
        writer.WriteLine(FormattableString.Invariant($"[JsonUnion(TypeClassifier = typeof({u.Name}JsonTypeClassifier))]"));
        writer.WriteLine(FormattableString.Invariant($"public readonly union {u.Name}({string.Join(", ", u.CaseTypes)})"));
        writer.WriteLine("{");
        if (u.HasNullCase)
        {
            writer.WriteLine("    /// <summary>");
            writer.WriteLine("    /// Gets the <c>null</c> value of the union.");
            writer.WriteLine("    /// </summary>");
            writer.WriteLine(FormattableString.Invariant($"    public static {u.Name} Null => default;"));
            writer.WriteLine();
        }
        if (u.Scalars.Count > 0 && !u.IsLspAny)
        {
            writer.WriteLine("    /// <inheritdoc/>");
            writer.WriteLine("    public override string ToString() => Value switch");
            writer.WriteLine("    {");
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
                writer.WriteLine(FormattableString.Invariant($"        {expr},"));
            }
            writer.WriteLine("        _ => string.Empty");
            writer.WriteLine("    };");
        }
        writer.WriteLine("}");
        writer.WriteLine();
        writer.WriteLine("/// <summary>");
        writer.WriteLine(FormattableString.Invariant($"/// A JSON type classifier for disambiguating <see cref=\"{u.Name}\"/> case types."));
        writer.WriteLine("/// </summary>");
        EmitGeneratedCodeAttributes(writer);
        writer.WriteLine(FormattableString.Invariant($"public sealed class {u.Name}JsonTypeClassifier : LspUnionJsonTypeClassifierFactory<{u.Name}>"));
        writer.WriteLine("{");
        if (u.Scalars.Count > 0)
        {
            writer.WriteLine("    /// <inheritdoc/>");
            writer.WriteLine("    protected override Type? ClassifyScalar(ref Utf8JsonReader reader) => reader.TokenType switch");
            writer.WriteLine("    {");
            foreach (var (pattern, type) in u.Scalars)
            {
                writer.WriteLine(FormattableString.Invariant($"        {pattern} => typeof({type}),"));
            }
            writer.WriteLine("        _ => null");
            writer.WriteLine("    };");
            writer.WriteLine();
        }
        if (u.Arrays.Count > 0)
        {
            writer.WriteLine("    /// <inheritdoc/>");
            EmitClassifyArray(writer, u);
            writer.WriteLine();
        }
        if (u.KindCases.Count > 0 || u.KindPresentCases.Count > 0 || u.PresenceCases.Count > 0 || u.DefaultObjectType is not null)
        {
            writer.WriteLine("    /// <inheritdoc/>");
            writer.WriteLine("    protected override Type? ClassifyObject(LspJsonTypeClassifier element)");
            writer.Write("        => ");
            EmitObjectChain(writer, u);
            writer.WriteLine(";");
            writer.WriteLine();
        }
        writer.WriteLine("}");
    }

    private void EmitClassifyArray(TextWriter writer, UnionInfo u)
    {
        var candidates = GetArrayCandidates(u);
        if (candidates.Count <= 1)
        {
            writer.WriteLine(FormattableString.Invariant($"    protected override Type? ClassifyArray(JsonElement element) => typeof({candidates[0].returnType});"));
            return;
        }
        writer.WriteLine("    protected override Type? ClassifyArray(JsonElement element)");
        writer.WriteLine("    {");
        writer.WriteLine("        if (element.GetArrayLength() == 0)");
        writer.WriteLine(FormattableString.Invariant($"            return typeof({candidates[0].returnType});"));
        writer.WriteLine("        JsonElement first = element[0];");
        foreach (var (returnType, elementType) in candidates)
        {
            string? property = FindDistinguishingProperty(elementType, candidates);
            if (property is null)
                continue;
            writer.WriteLine(FormattableString.Invariant($"        if (first.ValueKind == JsonValueKind.Object && first.TryGetProperty(\"{EscapeStringLiteral(property)}\", out _))"));
            writer.WriteLine(FormattableString.Invariant($"            return typeof({returnType});"));
        }
        writer.WriteLine(FormattableString.Invariant($"        return typeof({candidates[0].returnType});"));
        writer.WriteLine("    }");
    }

    private List<(string returnType, string elementType)> GetArrayCandidates(UnionInfo u)
    {
        var candidates = new List<(string returnType, string elementType)>();
        foreach (string array in u.Arrays)
            AddArrayCandidate(candidates, array, array);
        return candidates;

        void AddArrayCandidate(List<(string returnType, string elementType)> candidates, string entry, string returnType)
        {
            if (entry.StartsWith("List<", StringComparison.Ordinal) && entry.EndsWith('>'))
            {
                string elementType = entry["List<".Length..^1];
                if (!candidates.Contains((returnType, elementType)))
                    candidates.Add((returnType, elementType));
                return;
            }
            if (_unions.TryGetValue(entry, out var nested))
            {
                foreach (string nestedArray in nested.Arrays)
                    AddArrayCandidate(candidates, nestedArray, returnType);
                return;
            }
            if (!candidates.Contains((returnType, string.Empty)))
                candidates.Add((returnType, string.Empty));
        }
    }

    private string? FindDistinguishingProperty(string elementType, List<(string returnType, string elementType)> candidates)
    {
        if (!_flattened.TryGetValue(elementType, out var info))
            return null;
        var others = candidates
            .Where(c => c.elementType != elementType)
            .Select(c => _flattened.TryGetValue(c.elementType, out var other) ? other.Properties.Select(p => p.JsonName).ToHashSet(StringComparer.Ordinal) : [])
            .ToList();
        foreach (bool requiredOnly in (bool[])[true, false])
        {
            foreach (var property in info.Properties)
            {
                if (requiredOnly && property.Optional)
                    continue;
                if (others.Any(p => p.Contains(property.JsonName)))
                    continue;
                return property.JsonName;
            }
        }
        return null;
    }

    private void EmitObjectChain(TextWriter writer, UnionInfo u)
    {
        bool first = true;
        void WriteArm(string arm)
        {
            if (!first)
                writer.Write("\n             ?? ");
            writer.Write(arm);
            first = false;
        }
        foreach (var (kind, literal, type) in u.KindCases)
        {
            WriteArm($"element.Is<{type}>(i => i.GetString(i => i.{GetCSharpPropertyName(type, kind)}) == \"{literal}\")");
        }
        foreach (var (kind, type) in u.KindPresentCases)
        {
            WriteArm($"element.Is<{type}>(i => i.GetString(\"{kind}\") is not null)");
        }
        foreach (var (property, type) in u.PresenceCases)
        {
            WriteArm($"element.Is<{type}>(i => i.HasProperty(i => i.{GetCSharpPropertyName(type, property)}))");
        }
        WriteArm(u.DefaultObjectType is not null ? $"typeof({u.DefaultObjectType})" : "null");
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

    private void EmitDocs(TextWriter writer, string? documentation)
        => Emitter.WriteXmlDoc(writer, documentation, name => _typeNames.Contains(name) ? name : null);

    private static void EmitGeneratedCodeAttributes(TextWriter writer, bool includeExcludeFromCodeCoverage = true)
    {
        writer.WriteLine("[global::System.CodeDom.Compiler.GeneratedCode(\"Shimakaze.LanguageServerProtocol.Model.Generator\", \"1.0.0\")]");
        if (includeExcludeFromCodeCoverage)
            writer.WriteLine("[global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]");
    }

    private static void EmitAttributes(TextWriter writer, string? since, string? deprecated, string indent = "")
    {
        if (since is not null)
        {
            writer.WriteLine(FormattableString.Invariant($"{indent}[Since(\"{EscapeStringLiteral(since)}\")]"));
        }
        if (deprecated is not null)
        {
            writer.WriteLine(FormattableString.Invariant($"{indent}[Obsolete(\"{EscapeStringLiteral(deprecated)}\")]"));
        }
    }

    private static string EscapeStringLiteral(string value)
        => value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");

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
}