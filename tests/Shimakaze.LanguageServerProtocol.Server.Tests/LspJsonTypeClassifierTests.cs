using System.Text.Json;

using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class LspJsonTypeClassifierTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = LspJsonSerializerContext.Default,
    };

    [TestMethod]
    public void IsReturnsTypeWhenPredicateMatchesAndNullOtherwise()
    {
        using JsonDocument doc = JsonDocument.Parse("""{"kind":"markdown","value":"hi"}""");
        LspJsonTypeClassifier classifier = new(doc.RootElement, JsonOptions);

        Assert.AreEqual(doc.RootElement.GetRawText(), classifier.Element.GetRawText());
        Assert.AreEqual(typeof(MarkupContent), classifier.Is<MarkupContent>(c => c.HasProperty(m => m.Kind)));
        Assert.IsNull(classifier.Is<MarkupContent>(c => c.HasProperty("missing")));
    }

    [TestMethod]
    public void IsThrowsWhenTypeIsNotRegistered()
    {
        using JsonDocument doc = JsonDocument.Parse("{}");
        JsonSerializerOptions emptyOptions = new()
        {
            TypeInfoResolver = LspJsonSerializerContext.Default,
        };
        LspJsonTypeClassifier classifier = new(doc.RootElement, emptyOptions);

        Assert.ThrowsExactly<InvalidOperationException>(() => classifier.Is<LspJsonTypeClassifierTests>(_ => true));
    }

    [TestMethod]
    public void GenericClassifierHasPropertyGetStringAndGetBooleanWork()
    {
        using JsonDocument doc = JsonDocument.Parse("""{"kind":"plaintext","value":"abc","flag":true,"notStr":1,"notBool":"yes"}""");
        LspJsonTypeClassifier classifier = new(doc.RootElement, JsonOptions);

        var matched = classifier.Is<MarkupContent>(c =>
        {
            Assert.AreEqual(doc.RootElement.GetRawText(), c.Element.GetRawText());
            Assert.IsTrue(c.HasProperty(m => m.Kind));
            Assert.IsTrue(c.HasProperty("kind"));
            Assert.IsFalse(c.HasProperty("missing"));

            Assert.AreEqual("plaintext", c.GetString(m => m.Kind));
            Assert.AreEqual("plaintext", c.GetString("kind"));
            Assert.IsNull(c.GetString("notStr"));
            Assert.IsNull(c.GetString("missing"));

            Assert.IsTrue(c.GetBoolean("flag"));
            Assert.IsNull(c.GetBoolean("notBool"));
            Assert.IsNull(c.GetBoolean("missing"));
            return true;
        });

        Assert.AreEqual(typeof(MarkupContent), matched);
    }

    [TestMethod]
    public void GenericClassifierGetBooleanExpressionAndErrorPaths()
    {
        using JsonDocument doc = JsonDocument.Parse("""{"isIncomplete":false,"items":[]}""");
        LspJsonTypeClassifier classifier = new(doc.RootElement, JsonOptions);

        var matched = classifier.Is<Shimakaze.LanguageServerProtocol.Model.Completion.CompletionList>(c =>
        {
            Assert.IsFalse(c.GetBoolean(l => l.IsIncomplete));
            Assert.IsNull(c.GetString(l => l.IsIncomplete));
            Assert.ThrowsExactly<ArgumentException>(() => c.HasProperty(_ => "literal"));
            return true;
        });

        Assert.AreEqual(typeof(Shimakaze.LanguageServerProtocol.Model.Completion.CompletionList), matched);
    }
}
