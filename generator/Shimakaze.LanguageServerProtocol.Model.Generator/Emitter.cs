using System.Text.RegularExpressions;

namespace Shimakaze.LanguageServerProtocol.Model.Generator;

/// <summary>
/// Converts meta model documentation into XML doc comment text.
/// </summary>
public static partial class Emitter
{
    [GeneratedRegex(@"\{@link\s+([^}#]+?)(?:#([^}]+))?\}")]
    private static partial Regex LinkRegex();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex CodeRegex();

    /// <summary>
    /// Converts a documentation string into XML-safe doc text.
    /// </summary>
    /// <param name="text">The raw documentation from the meta model.</param>
    /// <param name="linkResolver">Resolves a <c>{@link}</c> target to a generated type name, or <c>null</c>.</param>
    /// <returns>The doc text, ready to be embedded in <c>///</c> lines.</returns>
    public static string ToXmlDoc(string? text, Func<string, string?> linkResolver)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }
        string s = text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
        s = LinkRegex().Replace(s, match =>
        {
            string target = match.Groups[1].Value.Trim();
            string? resolved = linkResolver(target);
            if (match.Groups[2].Success)
            {
                return $"<c>{target}.{match.Groups[2].Value}</c>";
            }
            return resolved is null ? target : $"<see cref=\"{resolved}\"/>";
        });
        s = CodeRegex().Replace(s, "<c>$1</c>");
        return StripJsdocTags(s);
    }

    /// <summary>
    /// Removes JSDoc block tags (<c>@since</c>, <c>@deprecated</c>) from the documentation text,
    /// including their continuation lines, since C# XML doc comments have no equivalent
    /// (the version/deprecation information is emitted via attributes instead).
    /// </summary>
    private static string StripJsdocTags(string text)
    {
        string[] lines = text.Split('\n');
        var result = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.TrimStart();
            bool hasTag = trimmed.StartsWith("@since", StringComparison.Ordinal)
                || trimmed.StartsWith("@deprecated", StringComparison.Ordinal)
                || trimmed.Contains("@since ", StringComparison.Ordinal)
                || trimmed.Contains("@deprecated ", StringComparison.Ordinal);
            if (hasTag)
            {
                while (i + 1 < lines.Length && !string.IsNullOrWhiteSpace(lines[i + 1]))
                {
                    i++;
                }
                continue;
            }
            result.Add(line);
        }
        return string.Join("\n", result).Trim();
    }
}