namespace Shimakaze.Sdk.BaseProtocol.Model;

public class BaseProtocolMessage(BaseProtocolHeader header, ReadOnlyMemory<byte> body)
{
    public BaseProtocolHeader Header { get; } = header;
    public ReadOnlyMemory<byte> Body { get; } = body;
}
