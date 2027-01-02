using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server.Tests;

[TestClass]
public sealed class JsonRpcDelegateRouterTests
{
    public TestContext TestContext { get; set; } = null!;

    public sealed record SamplePayload(int X, string Y);

    public sealed class InjectedService(string tag)
    {
        public string Tag { get; } = tag;
    }

    private static JsonSerializerOptions CreateOptions() => new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    private static JsonRpcServer CreateServer() => new() { JsonOptions = CreateOptions() };

    private sealed class ServiceProviderJsonRpcServer : JsonRpcServer, IServiceProvider
    {
        private readonly InjectedService _service;

        public ServiceProviderJsonRpcServer(InjectedService service)
        {
            _service = service;
            JsonOptions = CreateOptions();
        }

        public object? GetService(Type serviceType) => serviceType == typeof(InjectedService) ? _service : null;
    }

    [JsonRpcMethod("sync/add")]
    private delegate object SyncAddHandler(int a, int b = 5);

    [JsonRpcMethod("async/taskResult")]
    private delegate object TaskResultHandler([JsonRpcParams] SamplePayload payload, CancellationToken ct);

    [JsonRpcMethod("async/valueTaskResult")]
    private delegate object ValueTaskResultHandler(SamplePayload singleObj);

    [JsonRpcMethod("async/taskVoid")]
    private delegate object TaskVoidHandler(JsonRpcContext context, JsonRpcRequest request, IServiceProvider? sp, JsonElement raw, InjectedService? svc);

    [JsonRpcMethod("async/valueTaskVoid")]
    private delegate object ValueTaskVoidHandler();

    [JsonRpcMethod("sync/null")]
    private delegate object? NullResultHandler();

    [JsonRpcMethod("err/rpc")]
    private delegate object ThrowsRpcHandler();

    [JsonRpcMethod("err/general")]
    private delegate object ThrowsGeneralHandler();

    private delegate object NoAttrHandler();

    private delegate int DirectReturnHandler();

    [TestMethod]
    public void TryAddThrowsWhenReturnTypeIsAssignableToTResult()
    {
        JsonRpcServer server = new();
        Assert.ThrowsExactly<InvalidOperationException>(() => server.TryAdd<DirectReturnHandler, int>(() => 1));
    }

    [TestMethod]
    public void TryAddReturnsFalseWhenDelegateMissingMethodAttribute()
    {
        JsonRpcServer server = new();
        Assert.IsFalse(server.TryAdd<NoAttrHandler, int>(() => 1));
    }

    private static object SyncAddMethod(int a, int b = 5) => a + b;

    [TestMethod]
    public async Task TryAddHandlesPositionalNamedAndDefaultParameters()
    {
        JsonRpcServer server = CreateServer();
        Assert.IsTrue(server.TryAdd<SyncAddHandler, int>(SyncAddMethod));

        var byPos = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"sync/add","params":[10,20]}""", TestContext.CancellationToken);
        Assert.AreEqual(30, byPos!.Value.GetProperty("result").GetInt32());

        var byName = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"sync/add","params":{"a":7,"b":8}}""", TestContext.CancellationToken);
        Assert.AreEqual(15, byName!.Value.GetProperty("result").GetInt32());

        var withDefault = await server.DispatchAsync("""{"jsonrpc":"2.0","id":3,"method":"sync/add","params":{"a":4}}""", TestContext.CancellationToken);
        Assert.AreEqual(9, withDefault!.Value.GetProperty("result").GetInt32());
    }

    [TestMethod]
    public async Task TryAddHandlesTaskResultAndWholeParamsAttribute()
    {
        JsonRpcServer server = CreateServer();
        Assert.IsTrue(server.TryAdd<TaskResultHandler, Task<string>>((payload, ct) =>
            Task.FromResult($"{payload.X}:{payload.Y}:{ct.CanBeCanceled}")));

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"async/taskResult","params":{"x":3,"y":"ok"}}""", TestContext.CancellationToken);
        Assert.StartsWith("3:ok:", reply!.Value.GetProperty("result").GetString());
    }

    [TestMethod]
    [SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "Testing boxed ValueTask<T> return path in DelegateHandlerContext")]
    public async Task TryAddHandlesValueTaskResultAndSingleBindableParamObject()
    {
        JsonRpcServer server = CreateServer();
        Assert.IsTrue(server.TryAdd<ValueTaskResultHandler, ValueTask<int>>(singleObj =>
            new ValueTask<int>(singleObj.X * 2)));

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"async/valueTaskResult","params":{"x":21,"y":"z"}}""", TestContext.CancellationToken);
        Assert.AreEqual(42, reply!.Value.GetProperty("result").GetInt32());
    }

    [TestMethod]
    public async Task TryAddHandlesTaskAndValueTaskVoidAndInvocationParameters()
    {
        InjectedService injected = new("di-ok");
        ServiceProviderJsonRpcServer server = new(injected);

        string? capturedMethod = null;
        string? capturedTag = null;
        JsonValueKind capturedRawKind = JsonValueKind.Undefined;

        Assert.IsTrue(server.TryAdd<TaskVoidHandler, Task>((context, request, sp, raw, svc) =>
        {
            Assert.IsNotNull(context);
            Assert.AreSame(server, sp);
            capturedMethod = request.Method;
            capturedTag = svc?.Tag;
            capturedRawKind = raw.ValueKind;
            return Task.CompletedTask;
        }));
        Assert.IsTrue(server.TryAdd<ValueTaskVoidHandler, ValueTask>(() => ValueTask.CompletedTask));
        Assert.IsTrue(server.TryAdd<NullResultHandler, string>(() => null));

        var r1 = await server.DispatchAsync("""{"jsonrpc":"2.0","method":"async/taskVoid","params":[1,2]}""", TestContext.CancellationToken);
        Assert.IsNull(r1);
        Assert.AreEqual("async/taskVoid", capturedMethod);
        Assert.AreEqual("di-ok", capturedTag);
        Assert.AreEqual(JsonValueKind.Array, capturedRawKind);

        var r2 = await server.DispatchAsync("""{"jsonrpc":"2.0","method":"async/valueTaskVoid"}""", TestContext.CancellationToken);
        Assert.IsNull(r2);

        // Notification returns null
        var notifReply = await server.DispatchAsync("""{"jsonrpc":"2.0","method":"sync/null"}""", TestContext.CancellationToken);
        Assert.IsNull(notifReply);
    }

    [TestMethod]
    public async Task TryAddPropagatesJsonRpcExceptionAndWrapsGeneralException()
    {
        JsonRpcServer server = CreateServer();
        Assert.IsTrue(server.TryAdd<ThrowsRpcHandler, int>(() => throw new JsonRpcException(-32010, "rpc-fail")));
        Assert.IsTrue(server.TryAdd<ThrowsGeneralHandler, int>(() => throw new InvalidOperationException("gen-fail")));

        var r1 = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"err/rpc"}""", TestContext.CancellationToken);
        Assert.AreEqual(-32010, r1!.Value.GetProperty("error").GetProperty("code").GetInt32());
        Assert.AreEqual("rpc-fail", r1.Value.GetProperty("error").GetProperty("message").GetString());

        var r2 = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"err/general"}""", TestContext.CancellationToken);
        Assert.AreEqual((int)JsonRpcErrorCode.InternalError, r2!.Value.GetProperty("error").GetProperty("code").GetInt32());
        Assert.AreEqual("gen-fail", r2.Value.GetProperty("error").GetProperty("message").GetString());
    }

    [TestMethod]
    public async Task GroupHandlesEmptyMethodName()
    {
        JsonRpcServer server = new();
        var group = server.AddGroup("root");
        Assert.IsTrue(group.TryAdd(string.Empty, c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value, JsonElement.Parse("99"));
            return Task.CompletedTask;
        }));

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"root"}""", TestContext.CancellationToken);
        Assert.AreEqual(99, reply!.Value.GetProperty("result").GetInt32());
        Assert.IsTrue(group.Remove(string.Empty));
    }
}