using Shimakaze.BaseProtocol.Model;

namespace Shimakaze.BaseProtocol.Server.Tests;

[TestClass]
public sealed class BaseProtocolHeaderTests
{
    [TestMethod]
    public void ConstructorSetsPropertiesForValidHeaders()
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Length"] = "42",
            ["Content-Type"] = "application/vscode-jsonrpc; charset=utf-8",
        };

        BaseProtocolHeader header = new(headers);

        Assert.AreSame(headers, header.Headers);
        Assert.AreEqual(42L, header.ContentLength);
        Assert.AreEqual("application/vscode-jsonrpc", header.ContentType.MediaType);
        Assert.AreEqual("utf-8", header.ContentType.CharSet);
    }

    [TestMethod]
    public void ConstructorAllowsZeroContentLength()
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Length"] = "0",
            ["Content-Type"] = "application/json",
        };

        BaseProtocolHeader header = new(headers);

        Assert.AreEqual(0L, header.ContentLength);
    }

    [TestMethod]
    public void ConstructorThrowsWhenContentLengthMissing()
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Type"] = "application/json",
        };

        Assert.ThrowsExactly<ArgumentException>(() => new BaseProtocolHeader(headers));
    }

    [TestMethod]
    [DataRow("not-a-number")]
    [DataRow("-1")]
    [DataRow("")]
    public void ConstructorThrowsWhenContentLengthInvalid(string contentLength)
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Length"] = contentLength,
            ["Content-Type"] = "application/json",
        };

        Assert.ThrowsExactly<ArgumentException>(() => new BaseProtocolHeader(headers));
    }

    [TestMethod]
    public void ConstructorThrowsWhenContentTypeMissing()
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Length"] = "10",
        };

        Assert.ThrowsExactly<ArgumentException>(() => new BaseProtocolHeader(headers));
    }

    [TestMethod]
    public void ParseParsesCaseInsensitiveHeadersAndTrimsValues()
    {
        string raw = "content-length:  128 \r\nCONTENT-TYPE: application/json; charset=utf-8\r\nX-Custom: a:b";

        BaseProtocolHeader header = BaseProtocolHeader.Parse(raw);

        Assert.AreEqual(128L, header.ContentLength);
        Assert.AreEqual("application/json", header.ContentType.MediaType);
        Assert.AreEqual("a:b", header.Headers["x-custom"]);
    }

    [TestMethod]
    public void ParseThrowsFormatExceptionOnMalformedLine()
    {
        string raw = "Content-Length: 10\r\nMalformedHeaderWithoutColon\r\nContent-Type: application/json";

        Assert.ThrowsExactly<FormatException>(() => BaseProtocolHeader.Parse(raw));
    }

    [TestMethod]
    public void MessageExposesHeaderAndBody()
    {
        BaseProtocolHeader header = BaseProtocolHeader.Parse("Content-Length: 2\r\nContent-Type: application/json");
        byte[] body = [1, 2];

        BaseProtocolMessage message = new(header, body);

        Assert.AreSame(header, message.Header);
        Assert.HasCount(2, message.Body.ToArray());
        Assert.AreEqual((byte)1, message.Body.Span[0]);
        Assert.AreEqual((byte)2, message.Body.Span[1]);
    }
}