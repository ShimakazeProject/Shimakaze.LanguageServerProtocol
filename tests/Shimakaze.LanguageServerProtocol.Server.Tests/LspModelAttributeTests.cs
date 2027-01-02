using System.Text;
using System.Text.Json;

using Shimakaze.LanguageServerProtocol.Model;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class LspModelAttributeTests
{
    [TestMethod]
    public void ClientCapabilityAttributeStoresCapability()
    {
        ClientCapabilityAttribute attr = new("textDocument.hover");
        Assert.AreEqual("textDocument.hover", attr.Capability);
    }

    [TestMethod]
    public void ServerCapabilityAttributeStoresCapability()
    {
        ServerCapabilityAttribute attr = new("hoverProvider");
        Assert.AreEqual("hoverProvider", attr.Capability);
    }

    [TestMethod]
    public void DirectionAttributeStoresDirection()
    {
        DirectionAttribute attr = new(MessageDirection.ClientToServer);
        Assert.AreEqual(MessageDirection.ClientToServer, attr.Direction);
    }

    [TestMethod]
    public void SinceAttributeStoresVersion()
    {
        SinceAttribute attr = new("3.17.0");
        Assert.AreEqual("3.17.0", attr.Version);
    }

    [TestMethod]
    public void LspUnionJsonTypeClassifierFactoryDefaultMethodsReturnNull()
    {
        TestClassifierFactory factory = new();
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LspJsonSerializerContext.Default,
        };
        using JsonDocument objDoc = JsonDocument.Parse("{}");
        using JsonDocument arrDoc = JsonDocument.Parse("[]");
        Utf8JsonReader scalarReader = new(Encoding.UTF8.GetBytes("123"));
        Assert.IsTrue(scalarReader.Read());

        Assert.IsNull(factory.InvokeClassifyObject(new LspJsonTypeClassifier(objDoc.RootElement, options)));
        Assert.IsNull(factory.InvokeClassifyArray(arrDoc.RootElement));
        Assert.IsNull(factory.InvokeClassifyScalar(ref scalarReader));
    }

    private sealed class TestClassifierFactory : LspUnionJsonTypeClassifierFactory<object>
    {
        public Type? InvokeClassifyObject(LspJsonTypeClassifier element) => ClassifyObject(element);

        public Type? InvokeClassifyArray(JsonElement element) => ClassifyArray(element);

        public Type? InvokeClassifyScalar(ref Utf8JsonReader reader) => ClassifyScalar(ref reader);
    }
}
