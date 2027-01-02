using System.Net.Mime;

namespace Shimakaze.BaseProtocol.Model;

/// <summary>
/// Represents the headers required to frame a base-protocol message.
/// </summary>
public class BaseProtocolHeader
{
    /// <summary>
    /// Gets the header values keyed by their case-insensitive names.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>
    /// Gets the number of bytes in the message body.
    /// </summary>
    public long ContentLength { get; }

    /// <summary>
    /// Gets the parsed media type of the message body.
    /// </summary>
    public ContentType ContentType { get; }

    /// <summary>
    /// Initializes a header model from the supplied header values.
    /// </summary>
    /// <param name="headers">The header values, including <c>Content-Length</c> and <c>Content-Type</c>.</param>
    /// <exception cref="ArgumentException">
    /// A required header is missing or the content length is invalid.
    /// </exception>
    public BaseProtocolHeader(IReadOnlyDictionary<string, string> headers)
    {
        if (!headers.TryGetValue("Content-Length", out string? contentLength))
            throw new ArgumentException("Missing Content-Length header", nameof(headers));

        if (!long.TryParse(contentLength, out long length) || length < 0)
            throw new ArgumentException("Invalid Content-Length header", nameof(headers));

        if (!headers.TryGetValue("Content-Type", out string? contentType))
            throw new ArgumentException("Missing Content-Type header", nameof(headers));

        Headers = headers;
        ContentLength = length;
        ContentType = new ContentType(contentType);
    }

    /// <summary>
    /// Parses a CRLF-delimited header block into a header model.
    /// </summary>
    /// <param name="headerString">The header block, with one name-value pair per line.</param>
    /// <returns>The parsed header model.</returns>
    /// <exception cref="FormatException">
    /// A header line does not contain a name and value separated by a colon.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A required header is missing or the content length is invalid.
    /// </exception>
    public static BaseProtocolHeader Parse(string headerString)
    {
        Dictionary<string, string> headers = [with(StringComparer.OrdinalIgnoreCase)];
        string[] lines = headerString.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        foreach (string line in lines)
        {
            if (line.Split(':', 2, StringSplitOptions.TrimEntries) is not { Length: 2 } parts)
                throw new FormatException($"Invalid header line: {line}");

            headers[parts[0]] = parts[1];
        }

        return new BaseProtocolHeader(headers);
    }
}