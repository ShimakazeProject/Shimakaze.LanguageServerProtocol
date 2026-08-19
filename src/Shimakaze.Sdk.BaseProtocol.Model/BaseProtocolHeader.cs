using System.Net.Mime;

namespace Shimakaze.Sdk.BaseProtocol.Model;

public class BaseProtocolHeader
{
    public IReadOnlyDictionary<string, string> Headers { get; }
    public long ContentLength { get; }
    public ContentType ContentType { get; }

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
