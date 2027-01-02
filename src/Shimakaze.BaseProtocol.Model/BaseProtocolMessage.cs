namespace Shimakaze.BaseProtocol.Model;

/// <summary>
/// Represents a base-protocol message containing parsed headers and its body bytes.
/// </summary>
/// <param name="header">The parsed headers that describe the message body.</param>
/// <param name="body">The message body as read-only memory.</param>
public class BaseProtocolMessage(BaseProtocolHeader header, ReadOnlyMemory<byte> body)
{
    /// <summary>
    /// Gets the parsed headers associated with this message.
    /// </summary>
    public BaseProtocolHeader Header { get; } = header;

    /// <summary>
    /// Gets the message body bytes.
    /// </summary>
    public ReadOnlyMemory<byte> Body { get; } = body;
}