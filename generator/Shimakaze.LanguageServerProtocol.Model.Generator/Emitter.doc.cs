using System.Globalization;
using System.Text.RegularExpressions;

namespace Shimakaze.LanguageServerProtocol.Model.Generator;

public sealed partial class Emitter
{
    [GeneratedRegex(@"\{@link\s+([^}#]+?)(?:#([^}]+))?\}")]
    private static partial Regex LinkRegex();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex CodeRegex();

    /// <summary>
    /// Writes a documentation string as XML doc comment lines to the specified writer.
    /// </summary>
    /// <param name="writer">The writer that receives the comment lines.</param>
    /// <param name="text">The raw documentation from the meta model.</param>
    /// <param name="linkResolver">
    /// Resolves a <c>{@link}</c> target to a generated type name, or <c>null</c>.
    /// </param>
    /// <returns><see langword="true"/> if the documentation was written; otherwise <see langword="false"/>.</returns>
    public static bool WriteXmlDoc(TextWriter writer, string? text, Func<string, string?> linkResolver)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        string s = text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
        s = LinkRegex().Replace(s, match =>
        {
            string target = match.Groups[1].Value.Trim();
            string? resolved = linkResolver(target);
            if (match.Groups[2].Success)
                return $"<c>{target}.{match.Groups[2].Value}</c>";
            return resolved is null ? target : $"<see cref=\"{resolved}\"/>";
        });
        s = CodeRegex().Replace(s, "<c>$1</c>");
        s = StripJsdocTags(s);
        writer.WriteLine("/// <summary>");
        foreach (string line in s.Split('\n'))
        {
            if (line.Length == 0)
                writer.WriteLine("///");
            else
            {
                writer.Write("/// ");
                writer.WriteLine(line);
            }
        }
        writer.WriteLine("/// </summary>");
        return true;
    }

    /// <summary>
    /// Removes JSDoc block tags ( <c>@since</c>, <c>@deprecated</c>) from the documentation text,
    /// including their continuation lines, since C# XML doc comments have no equivalent (the
    /// version/deprecation information is emitted via attributes instead).
    /// </summary>
    private static string StripJsdocTags(string text)
    {
        using var reader = new StringReader(text);
        using var result = new StringWriter(CultureInfo.InvariantCulture);
        bool hasLine = false;
        bool skippingContinuation = false;
        while (reader.ReadLine() is { } line)
        {
            if (skippingContinuation && !string.IsNullOrWhiteSpace(line))
                continue;
            skippingContinuation = false;
            string trimmed = line.TrimStart();
            bool hasTag = trimmed.StartsWith("@since", StringComparison.Ordinal)
                || trimmed.StartsWith("@deprecated", StringComparison.Ordinal)
                || trimmed.Contains("@since ", StringComparison.Ordinal)
                || trimmed.Contains("@deprecated ", StringComparison.Ordinal);
            if (hasTag)
            {
                skippingContinuation = true;
                continue;
            }
            if (hasLine)
                result.Write('\n');
            result.Write(line);
            hasLine = true;
        }
        return result.ToString().Trim();
    }
}