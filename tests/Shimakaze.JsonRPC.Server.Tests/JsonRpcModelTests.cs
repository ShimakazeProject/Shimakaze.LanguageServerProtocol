using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server.Tests;

[TestClass]
public sealed class JsonRpcModelTests
{
    [TestMethod]
    public void JsonRpcBatchConstructorsWork()
    {
        JsonRpcBatch empty = [];
        Assert.IsEmpty(empty);

        JsonRpcRequest req = JsonRpcRequest.Create("ping", new JsonRpcId(1));
        JsonRpcBatch populated = [with([req])];
        Assert.HasCount(1, populated);
        Assert.AreSame(req, populated[0]);
    }

    [TestMethod]
    public void JsonRpcErrorFactoriesAndDefaultMessagesWork()
    {
        Assert.AreEqual("Parse error", JsonRpcError.GetDefaultMessage(JsonRpcErrorCode.ParseError));
        Assert.AreEqual("Invalid Request", JsonRpcError.GetDefaultMessage(JsonRpcErrorCode.InvalidRequest));
        Assert.AreEqual("Method not found", JsonRpcError.GetDefaultMessage(JsonRpcErrorCode.MethodNotFound));
        Assert.AreEqual("Invalid params", JsonRpcError.GetDefaultMessage(JsonRpcErrorCode.InvalidParams));
        Assert.AreEqual("Internal error", JsonRpcError.GetDefaultMessage(JsonRpcErrorCode.InternalError));
        Assert.IsNull(JsonRpcError.GetDefaultMessage((JsonRpcErrorCode)(-32050)));

        var defaultErr = JsonRpcError.FromCode(JsonRpcErrorCode.ParseError);
        Assert.AreEqual(JsonRpcErrorCode.ParseError, defaultErr.Code);
        Assert.AreEqual("Parse error", defaultErr.Message);
        Assert.IsNull(defaultErr.Data);

        var unknownCodeErr = JsonRpcError.FromCode((JsonRpcErrorCode)(-32050));
        Assert.AreEqual(string.Empty, unknownCodeErr.Message);

        var data = JsonElement.Parse("\"details\"");
        var customErr = JsonRpcError.FromCode(JsonRpcErrorCode.InvalidParams, "bad", data);
        Assert.AreEqual("bad", customErr.Message);
        Assert.AreEqual("details", customErr.Data!.Value.GetString());

        var serverErr = JsonRpcError.ServerError(-32001, "custom", data);
        Assert.AreEqual((JsonRpcErrorCode)(-32001), serverErr.Code);
        Assert.AreEqual("custom", serverErr.Message);
        Assert.AreEqual("details", serverErr.Data!.Value.GetString());
    }

    [TestMethod]
    public void JsonRpcIdToStringSerializationAndEqualityWork()
    {
        JsonRpcId nullId = JsonRpcId.Null;
        JsonRpcId numId = new(42L);
        JsonRpcId strId = new("abc");

        Assert.AreEqual(string.Empty, nullId.ToString());
        Assert.AreEqual("42", numId.ToString());
        Assert.AreEqual("abc", strId.ToString());

        var deserializedNum = JsonSerializer.Deserialize("42", JsonRpcJsonSerializerContext.Default.JsonRpcId);
        var deserializedStr = JsonSerializer.Deserialize("\"abc\"", JsonRpcJsonSerializerContext.Default.JsonRpcId);
        Assert.AreEqual("42", deserializedNum.ToString());
        Assert.AreEqual("abc", deserializedStr.ToString());

        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize("true", JsonRpcJsonSerializerContext.Default.JsonRpcId));
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize("1.5", JsonRpcJsonSerializerContext.Default.JsonRpcId));

        var comparer = JsonRpcIdEqualityComparer.Instance;
        Assert.IsTrue(comparer.Equals(nullId, JsonRpcId.Null));
        Assert.IsFalse(comparer.Equals(nullId, numId));
        Assert.IsFalse(comparer.Equals(numId, nullId));
        Assert.IsTrue(comparer.Equals(numId, new JsonRpcId(42L)));
        Assert.IsFalse(comparer.Equals(numId, new JsonRpcId(43L)));
        Assert.IsFalse(comparer.Equals(numId, strId));
        Assert.IsTrue(comparer.Equals(strId, new JsonRpcId("abc")));
        Assert.IsFalse(comparer.Equals(strId, new JsonRpcId("def")));
        Assert.IsFalse(comparer.Equals(strId, numId));

        Assert.AreEqual(0, comparer.GetHashCode(nullId));
        Assert.AreEqual(comparer.GetHashCode(numId), comparer.GetHashCode(new JsonRpcId(42L)));
        Assert.AreEqual(comparer.GetHashCode(strId), comparer.GetHashCode(new JsonRpcId("abc")));
    }

    [TestMethod]
    public void JsonRpcParamsSerializationWorks()
    {
        Assert.IsNull(JsonRpcParams.Omitted.Value);

        var arr = JsonSerializer.Deserialize("[1,2]", JsonRpcJsonSerializerContext.Default.JsonRpcParams);
        Assert.IsInstanceOfType<JsonElement[]>(arr.Value);

        var obj = JsonSerializer.Deserialize("{\"a\":1}", JsonRpcJsonSerializerContext.Default.JsonRpcParams);
        Assert.IsInstanceOfType<Dictionary<string, JsonElement>>(obj.Value);

        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize("123", JsonRpcJsonSerializerContext.Default.JsonRpcParams));
    }

    [TestMethod]
    public void JsonRpcRequestResponseAndAttributesWork()
    {
        JsonRpcRequest req = JsonRpcRequest.Create("test", new JsonRpcId(1), JsonRpcParams.Omitted);
        Assert.AreEqual(JsonRpcProtocol.Version, req.JsonRpc);
        Assert.AreEqual("test", req.Method);
        Assert.IsFalse(req.IsNotification);

        JsonRpcRequest notif = JsonRpcRequest.CreateNotification("notify");
        Assert.IsTrue(notif.IsNotification);
        Assert.IsNull(notif.Id);

        JsonRpcResponse ok = JsonRpcResponse.Success(new JsonRpcId(1), JsonElement.Parse("true"));
        Assert.AreEqual(JsonRpcProtocol.Version, ok.JsonRpc);
        Assert.IsFalse(ok.IsError);
        Assert.IsTrue(ok.Result!.Value.GetBoolean());

        JsonRpcResponse fail = JsonRpcResponse.Failure(new JsonRpcId(1), JsonRpcError.FromCode(JsonRpcErrorCode.InternalError));
        Assert.IsTrue(fail.IsError);
        Assert.IsNotNull(fail.Error);

        JsonRpcMethodAttribute methodAttr = new("m/op");
        Assert.AreEqual("m/op", methodAttr.Method);

        JsonRpcParamsAttribute paramsAttr = new();
        Assert.IsNotNull(paramsAttr);
    }
}