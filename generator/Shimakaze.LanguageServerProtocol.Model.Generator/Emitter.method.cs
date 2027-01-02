namespace Shimakaze.LanguageServerProtocol.Model.Generator;

public sealed partial class Emitter
{
    private void EmitMethods(TextWriter writer)
    {
        writer.WriteLine("#pragma warning disable CS1591");
        writer.WriteLine("#pragma warning disable CS0618");
        writer.WriteLine();
        writer.WriteLine(FormattableString.Invariant($"namespace {_namespace};"));
        writer.WriteLine();
        writer.WriteLine("/// <summary>");
        writer.WriteLine("/// The method names of the LSP protocol (version 3.18).");
        writer.WriteLine("/// </summary>");
        EmitGeneratedCodeAttributes(writer);
        writer.WriteLine("public static class LspMethods");
        writer.WriteLine("{");
        writer.WriteLine("    /// <summary>");
        writer.WriteLine("    /// The method names of LSP requests.");
        writer.WriteLine("    /// </summary>");
        writer.WriteLine("    public static class Request");
        writer.WriteLine("    {");
        foreach (var r in _meta.Requests)
        {
            writer.WriteLine(FormattableString.Invariant($"        public const string {MethodConstantName(r.TypeName)} = \"{r.Method}\";"));
        }
        writer.WriteLine("    }");
        writer.WriteLine();
        writer.WriteLine("    /// <summary>");
        writer.WriteLine("    /// The method names of LSP notifications.");
        writer.WriteLine("    /// </summary>");
        writer.WriteLine("    public static class Notification");
        writer.WriteLine("    {");
        foreach (var n in _meta.Notifications)
        {
            writer.WriteLine(FormattableString.Invariant($"        public const string {MethodConstantName(n.TypeName)} = \"{n.Method}\";"));
        }
        writer.WriteLine("    }");
        writer.WriteLine("}");
    }

    private static string MethodConstantName(string typeName)
    {
        string name = typeName.EndsWith("Request", StringComparison.Ordinal) ? typeName[..^"Request".Length] : typeName;
        name = name.EndsWith("Notification", StringComparison.Ordinal) ? name[..^"Notification".Length] : name;
        return name;
    }
}