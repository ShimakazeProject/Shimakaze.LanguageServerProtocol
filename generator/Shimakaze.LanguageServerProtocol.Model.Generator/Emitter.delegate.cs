namespace Shimakaze.LanguageServerProtocol.Model.Generator;

public sealed partial class Emitter
{
    private int EmitDelegates(string outputDirectory)
    {
        int fileCount = 0;
        foreach (var request in _meta.Requests)
        {
            WriteTypeFile(outputDirectory, "Delegates", request.TypeName, writer => EmitDelegate(writer, request, isRequest: true));
            fileCount++;
        }
        foreach (var notification in _meta.Notifications)
        {
            WriteTypeFile(outputDirectory, "Delegates", notification.TypeName, writer => EmitDelegate(writer, notification, isRequest: false));
            fileCount++;
        }
        return fileCount;
    }

    private void EmitDelegate(TextWriter writer, MessageDef message, bool isRequest)
    {
        string? paramsType = message.Params is null
            ? null
            : ResolveType(message.Params, $"{message.TypeName}.params");
        string? resultType = isRequest ? ResolveMessageResultType(message) : null;

        EmitDelegateDocs(writer, message, isRequest, paramsType is not null, resultType is not null);

        writer.WriteLine(FormattableString.Invariant($"[global::Shimakaze.JsonRPC.Model.JsonRpcMethod(\"{EscapeStringLiteral(message.Method)}\")]"));
        writer.WriteLine(FormattableString.Invariant($"[Direction({GetMessageDirection(message)})]"));
        if (message.ClientCapability is not null)
            writer.WriteLine(FormattableString.Invariant($"[ClientCapability(\"{EscapeStringLiteral(message.ClientCapability)}\")]"));

        if (message.ServerCapability is not null)
            writer.WriteLine(FormattableString.Invariant($"[ServerCapability(\"{EscapeStringLiteral(message.ServerCapability)}\")]"));

        EmitGeneratedCodeAttributes(writer, includeExcludeFromCodeCoverage: false);
        EmitAttributes(writer, message.Since, message.Deprecated);

        string returnType = resultType is null ? "Task" : $"Task<{resultType}>";
        writer.Write(FormattableString.Invariant($"public delegate {returnType} {message.TypeName}("));
        if (paramsType is not null)
            writer.Write(FormattableString.Invariant($"[global::Shimakaze.JsonRPC.Model.JsonRpcParams] {paramsType} @params, "));

        writer.WriteLine("CancellationToken cancellationToken = default);");
    }

    private void EmitDelegateDocs(TextWriter writer, MessageDef message, bool isRequest, bool hasParams, bool hasResult)
    {
        string kind = isRequest ? "request" : "notification";
        if (string.IsNullOrWhiteSpace(message.Documentation) || string.IsNullOrWhiteSpace(StripJsdocTags(message.Documentation)))
        {
            writer.WriteLine("/// <summary>");
            writer.WriteLine(FormattableString.Invariant($"/// Represents the <c>{message.Method}</c> {kind}."));
            writer.WriteLine("/// </summary>");
        }
        else
        {
            EmitDocs(writer, message.Documentation);
        }
        if (hasParams)
        {
            writer.WriteLine(FormattableString.Invariant($"/// <param name=\"params\">The {kind} parameters.</param>"));
        }
        writer.WriteLine("/// <param name=\"cancellationToken\">A token to monitor for cancellation requests.</param>");
        if (hasResult)
        {
            writer.WriteLine("/// <returns>The request result.</returns>");
        }
    }

    private static string GetMessageDirection(MessageDef message) => message.MessageDirection switch
    {
        "clientToServer" => "MessageDirection.ClientToServer",
        "serverToClient" => "MessageDirection.ServerToClient",
        "both" => "MessageDirection.Both",
        _ => throw new InvalidOperationException($"Unknown message direction '{message.MessageDirection}' for '{message.Method}'."),
    };
}