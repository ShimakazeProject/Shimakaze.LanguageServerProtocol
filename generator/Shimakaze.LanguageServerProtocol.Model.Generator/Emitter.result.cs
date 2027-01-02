namespace Shimakaze.LanguageServerProtocol.Model.Generator;

public sealed partial class Emitter
{
    private void RegisterMessageResultUnions()
    {
        foreach (var request in _meta.Requests)
        {
            ResolveMessageResultType(request);
        }
    }

    private string? ResolveMessageResultType(MessageDef request)
    {
        if (request.Result is null || IsNullType(request.Result))
            return null;
        string result = ResolveMessageType(request.Result, request, "Result", $"{request.TypeName}.result");
        if (HasNullCase(request.Result) && !result.EndsWith('?'))
            return $"{result}?";
        return result;
    }

    private string ResolveMessageType(TypeRef t, MessageDef message, string suffix, string owner) => t.Kind switch
    {
        "or" => ResolveMessageOr(t, message, suffix, owner),
        "array" => $"List<{ResolveMessageType(t.Element ?? throw new InvalidOperationException($"Array without element in '{owner}'."), message, suffix + "Item", owner)}>",
        "map" => $"Dictionary<string, {ResolveMessageType(t.GetMapValueType() ?? throw new InvalidOperationException($"Map without value type in '{owner}'."), message, suffix + "Item", owner)}>",
        _ => ResolveType(t, owner),
    };

    private string ResolveMessageOr(TypeRef t, MessageDef message, string suffix, string owner)
    {
        var items = t.Items ?? throw new InvalidOperationException($"Or without items in '{owner}'.");
        var nonNull = items.Where(i => i.Kind != "base" || i.Name != "null").ToList();
        if (nonNull.Count == 0)
            throw new InvalidOperationException($"Or without non-null cases in '{owner}'.");
        if (IsSingleNullable(t))
        {
            string inner = ResolveMessageType(nonNull[0], message, suffix, owner);
            return inner.EndsWith('?') ? inner : $"{inner}?";
        }
        return GetUnion(GetMessageTypeName(message, suffix), t, null, owner, message).Name;
    }

    private static bool IsNullType(TypeRef t) => t.Kind == "base" && t.Name == "null";

    private static bool HasNullCase(TypeRef t) => t.Kind == "or" && (t.Items?.Any(i => IsNullType(i)) ?? false);

    private static string GetMessageTypeName(MessageDef message, string suffix)
    {
        string baseName = message.TypeName.EndsWith("Request", StringComparison.Ordinal)
            ? message.TypeName[..^"Request".Length]
            : message.TypeName;
        return $"{baseName}{suffix}";
    }

    private int EmitResults(string outputDirectory)
    {
        int fileCount = 0;
        foreach (var u in _unionOrder)
        {
            if (!_resultUnionOwners.TryGetValue(u.Name, out var request))
                continue;

            WriteTypeFile(outputDirectory, "Results", u.Name, writer =>
            {
                EmitResultDocs(writer, request);
                EmitAttributes(writer, request.Since, request.Deprecated);
                EmitUnion(writer, u);
            });
            fileCount++;
        }
        return fileCount;
    }

    private static void EmitResultDocs(TextWriter writer, MessageDef request)
    {
        writer.WriteLine("/// <summary>");
        writer.WriteLine(FormattableString.Invariant($"/// The result type of the <c>{request.Method}</c> request."));
        writer.WriteLine("/// </summary>");
    }
}