using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server.Tests;

[TestClass]
public sealed class JsonRpcHandlerHelpersTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    [TestMethod]
    public void ExtractParamsHandlesPositionalNamedAndOmitted()
    {
        JsonRpcParams positional = new([JsonElement.Parse("1"), JsonElement.Parse("\"a\"")]);
        JsonRpcHandlerHelpers.ExtractParams(positional, Options, out var byPos, out var byName, out var raw);
        Assert.IsNotNull(byPos);
        Assert.HasCount(2, byPos);
        Assert.IsNull(byName);
        Assert.AreEqual(JsonValueKind.Array, raw.ValueKind);

        JsonRpcParams named = new(new Dictionary<string, JsonElement> { ["x"] = JsonElement.Parse("10") });
        JsonRpcHandlerHelpers.ExtractParams(named, Options, out byPos, out byName, out raw);
        Assert.IsNull(byPos);
        Assert.IsNotNull(byName);
        Assert.AreEqual(JsonValueKind.Object, raw.ValueKind);
        Assert.AreEqual(10, raw.GetProperty("x").GetInt32());

        JsonRpcHandlerHelpers.ExtractParams(null, Options, out byPos, out byName, out raw);
        Assert.IsNull(byPos);
        Assert.IsNull(byName);
        Assert.AreEqual(JsonValueKind.Undefined, raw.ValueKind);

        JsonRpcHandlerHelpers.ExtractParams(JsonRpcParams.Omitted, Options, out byPos, out byName, out raw);
        Assert.IsNull(byPos);
        Assert.IsNull(byName);
        Assert.AreEqual(JsonValueKind.Undefined, raw.ValueKind);
    }

    [TestMethod]
    public void CreateInternalErrorReturnsInternalErrorResponse()
    {
        var response = JsonRpcHandlerHelpers.CreateInternalError(new JsonRpcId(7), new InvalidOperationException("boom"));

        Assert.IsTrue(response.IsError);
        Assert.AreEqual("7", response.Id.ToString());
        Assert.AreEqual(JsonRpcErrorCode.InternalError, response.Error!.Code);
        Assert.AreEqual("boom", response.Error.Message);
    }

    [TestMethod]
    public void SerializeAndDeserializeRoundTrip()
    {
        var element = JsonRpcHandlerHelpers.Serialize(123, Options);
        int value = JsonRpcHandlerHelpers.Deserialize<int>(element, Options);
        Assert.AreEqual(123, value);
    }

    [TestMethod]
    public void JsonRpcExceptionConstructorsPopulateProperties()
    {
        var data = JsonElement.Parse("{\"k\":1}");
        JsonRpcException ex1 = new(-32005, "err1", data);
        Assert.AreEqual(-32005, ex1.Code);
        Assert.AreEqual("err1", ex1.Message);
        Assert.AreEqual(1, ex1.ErrorData!.Value.GetProperty("k").GetInt32());

        JsonRpcException ex2 = new(JsonRpcErrorCode.InvalidParams, "err2", data);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidParams, ex2.Code);
        Assert.AreEqual("err2", ex2.Message);
        Assert.IsNotNull(ex2.ErrorData);
    }
}