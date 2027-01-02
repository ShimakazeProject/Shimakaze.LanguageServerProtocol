using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server.Tests;

[TestClass]
public sealed class JsonRpcServerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task DispatchAsyncRequestReturnsResult()
    {
        JsonRpcServer server = new();
        server.TryAdd("echo", context =>
        {
            context.Response = JsonRpcResponse.Success(
                context.Request.Id!.Value,
                JsonSerializer.SerializeToElement("hello", JsonRpcJsonSerializerContext.Default.String));
            return Task.CompletedTask;
        });

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"echo"}""", TestContext.CancellationToken);
        Assert.IsNotNull(reply);
        Assert.AreEqual("hello", reply.Value.GetProperty("result").GetString());
    }

    [TestMethod]
    public async Task DispatchAsyncNotificationReturnsNull()
    {
        bool called = false;
        JsonRpcServer server = new();
        server.TryAdd("notify", _ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","method":"notify"}""", TestContext.CancellationToken);
        Assert.IsTrue(called);
        Assert.IsNull(reply);
    }

    [TestMethod]
    public async Task DispatchAsyncUnknownMethodReturnsMethodNotFound()
    {
        JsonRpcServer server = new();
        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"missing"}""", TestContext.CancellationToken);
        Assert.IsNotNull(reply);
        Assert.AreEqual((int)JsonRpcErrorCode.MethodNotFound, reply.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task DispatchAsyncInvalidJsonReturnsParseError()
    {
        JsonRpcServer server = new();
        var reply = await server.DispatchAsync("{invalid", TestContext.CancellationToken);
        Assert.IsNotNull(reply);
        Assert.AreEqual((int)JsonRpcErrorCode.ParseError, reply.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task AddGroupPrefixesMethodNames()
    {
        JsonRpcServer server = new();
        var group = server.AddGroup("math");
        group.TryAdd("one", context =>
        {
            context.Response = JsonRpcResponse.Success(
                context.Request.Id!.Value,
                JsonElement.Parse("1"));
            return Task.CompletedTask;
        });

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"math/one"}""", TestContext.CancellationToken);
        Assert.IsNotNull(reply);
        Assert.AreEqual(1, reply.Value.GetProperty("result").GetInt32());
    }

    [TestMethod]
    public async Task DispatchAsyncBatchMixedRequestsAndNotifications()
    {
        JsonRpcServer server = new();
        server.TryAdd("echo", context =>
        {
            context.Response = JsonRpcResponse.Success(context.Request.Id!.Value, JsonElement.Parse("\"ok\""));
            return Task.CompletedTask;
        });
        server.TryAdd("ping", _ => Task.CompletedTask);

        var reply = await server.DispatchAsync(
            """[{"jsonrpc":"2.0","id":1,"method":"echo"},{"jsonrpc":"2.0","method":"ping"}]""",
            TestContext.CancellationToken);
        Assert.IsNotNull(reply);
        Assert.AreEqual(JsonValueKind.Object, reply.Value.ValueKind);
        Assert.AreEqual("ok", reply.Value.GetProperty("result").GetString());
    }

    [TestMethod]
    public async Task DispatchAsyncEmptyBatchReturnsInvalidRequest()
    {
        JsonRpcServer server = new();
        var reply = await server.DispatchAsync("[]", TestContext.CancellationToken);
        Assert.IsNotNull(reply);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, reply.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task DispatchAsyncHandlerExceptionsReturnErrorResponses()
    {
        JsonRpcServer server = new();
        server.TryAdd("rpcError", _ => throw new JsonRpcException(-32099, "boom"));
        server.TryAdd("sysError", _ => throw new InvalidOperationException("oops"));

        var rpcReply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"rpcError"}""", TestContext.CancellationToken);
        Assert.IsNotNull(rpcReply);
        Assert.AreEqual(-32099, rpcReply.Value.GetProperty("error").GetProperty("code").GetInt32());

        var sysReply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"sysError"}""", TestContext.CancellationToken);
        Assert.IsNotNull(sysReply);
        Assert.AreEqual((int)JsonRpcErrorCode.InternalError, sysReply.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task AddOrUpdateAndRemoveWorkAsExpected()
    {
        JsonRpcServer server = new();
        server.AddOrUpdate("m", c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value, JsonElement.Parse("1"));
            return Task.CompletedTask;
        });
        server.AddOrUpdate("m", c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value, JsonElement.Parse("2"));
            return Task.CompletedTask;
        });

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"m"}""", TestContext.CancellationToken);
        Assert.AreEqual(2, reply!.Value.GetProperty("result").GetInt32());

        Assert.IsTrue(server.Remove("m"));
        Assert.IsFalse(server.Remove("m"));
    }

    [TestMethod]
    public async Task RequestCancellationTokenResolverIsInvoked()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        CancellationToken observed = default;

        JsonRpcServer server = new()
        {
            RequestCancellationTokenResolver = (_, _) => cts.Token,
        };
        server.TryAdd("c", context =>
        {
            observed = context.CancellationToken;
            context.Response = JsonRpcResponse.Success(context.Request.Id!.Value, JsonElement.Parse("null"));
            return Task.CompletedTask;
        });

        await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"c"}""", TestContext.CancellationToken);
        Assert.IsTrue(observed.IsCancellationRequested);
    }

    [TestMethod]
    public async Task DispatchAsyncInvalidEnvelopeReturnsInvalidRequest()
    {
        JsonRpcServer server = new();
        var r1 = await server.DispatchAsync("123", TestContext.CancellationToken);
        var r2 = await server.DispatchAsync("""{"jsonrpc":"1.0","id":1,"method":"a"}""", TestContext.CancellationToken);
        var r3 = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1}""", TestContext.CancellationToken);

        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, r1!.Value.GetProperty("error").GetProperty("code").GetInt32());
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, r2!.Value.GetProperty("error").GetProperty("code").GetInt32());
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, r3!.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task DispatchAsyncBatchWithAllNotificationsReturnsNull()
    {
        JsonRpcServer server = new();
        server.TryAdd("n", _ => Task.CompletedTask);

        var reply = await server.DispatchAsync("""[{"jsonrpc":"2.0","method":"n"},{"jsonrpc":"2.0","method":"n"}]""", TestContext.CancellationToken);
        Assert.IsNull(reply);
    }

    [TestMethod]
    public async Task DispatchAsyncBatchMultipleResponsesReturnsArray()
    {
        JsonRpcServer server = new();
        server.TryAdd("echo", c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value, JsonElement.Parse("1"));
            return Task.CompletedTask;
        });

        var reply = await server.DispatchAsync(
            """[{"jsonrpc":"2.0","id":1,"method":"echo"},{"jsonrpc":"2.0","id":2,"method":"echo"}]""",
            TestContext.CancellationToken);
        Assert.IsNotNull(reply);
        Assert.AreEqual(JsonValueKind.Array, reply.Value.ValueKind);
        Assert.AreEqual(2, reply.Value.GetArrayLength());
    }

    [TestMethod]
    public async Task DispatchAsyncInvalidParamsAndIdReturnsInvalidRequest()
    {
        JsonRpcServer server = new();
        server.TryAdd("a", _ => Task.CompletedTask);

        var badId = await server.DispatchAsync("""{"jsonrpc":"2.0","id":{},"method":"a"}""", TestContext.CancellationToken);
        var badParams = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"a","params":123}""", TestContext.CancellationToken);
        var noResponse = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"a"}""", TestContext.CancellationToken);

        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, badId!.Value.GetProperty("error").GetProperty("code").GetInt32());
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, badParams!.Value.GetProperty("error").GetProperty("code").GetInt32());
        Assert.AreEqual((int)JsonRpcErrorCode.InternalError, noResponse!.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task GroupAddOrUpdateRemoveAndJsonOptionsWork()
    {
        JsonRpcServer server = new();
        var group = server.AddGroup("g/");
        Assert.AreSame(server.JsonOptions, group.JsonOptions);

        group.AddOrUpdate("/op", c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value, JsonElement.Parse("42"));
            return Task.CompletedTask;
        });

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"g/op"}""", TestContext.CancellationToken);
        Assert.AreEqual(42, reply!.Value.GetProperty("result").GetInt32());
        Assert.IsTrue(group.Remove("op"));
        Assert.IsFalse(group.Remove("op"));
    }

    [TestMethod]
    public async Task DispatchAsyncCancellationTokenPropagatesWhenCancelled()
    {
        using CancellationTokenSource cts = new();
        JsonRpcServer server = new();
        server.TryAdd("slow", async c =>
        {
            await cts.CancelAsync();
            c.CancellationToken.ThrowIfCancellationRequested();
        });

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            async () => await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"slow"}""", cts.Token));
    }

    [TestMethod]
    public async Task DispatchAsyncCoversNotificationErrorsBatchNonObjectAndNullResult()
    {
        JsonRpcServer server = new();
        server.TryAdd("rpcErr", _ => throw new JsonRpcException(-32001, "fail", JsonElement.Parse("\"info\"")));
        server.TryAdd("sysErr", _ => throw new InvalidOperationException("boom"));
        server.TryAdd("nullResult", c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value);
            return Task.CompletedTask;
        });

        // Notification to unknown method, rpcErr, sysErr all return null
        Assert.IsNull(await server.DispatchAsync("""{"jsonrpc":"2.0","method":"unknown"}""", TestContext.CancellationToken));
        Assert.IsNull(await server.DispatchAsync("""{"jsonrpc":"2.0","method":"rpcErr"}""", TestContext.CancellationToken));
        Assert.IsNull(await server.DispatchAsync("""{"jsonrpc":"2.0","method":"sysErr"}""", TestContext.CancellationToken));

        // Request with JsonRpcException carrying data
        var rpcErr = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"rpcErr","params":null}""", TestContext.CancellationToken);
        Assert.AreEqual("info", rpcErr!.Value.GetProperty("error").GetProperty("data").GetString());

        // Request whose handler sets Success with null result gets JsonNull
        var nullRes = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"nullResult"}""", TestContext.CancellationToken);
        Assert.AreEqual(JsonValueKind.Null, nullRes!.Value.GetProperty("result").ValueKind);

        // Batch containing non-object element and non-string method/jsonrpc
        var batch = await server.DispatchAsync("""[123,{"jsonrpc":2,"id":1,"method":"a"},{"jsonrpc":"2.0","id":2,"method":456}]""", TestContext.CancellationToken);
        Assert.AreEqual(JsonValueKind.Array, batch!.Value.ValueKind);
        Assert.AreEqual(3, batch.Value.GetArrayLength());
    }
}