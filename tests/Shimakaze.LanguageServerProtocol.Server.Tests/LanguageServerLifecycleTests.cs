using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class LanguageServerLifecycleTests
{
    public TestContext TestContext { get; set; } = null!;

    private static LanguageServerOptions CreateOptions(bool handleLifecycle = true) => new()
    {
        ServerName = "LifecycleTest",
        ServerVersion = "2.0",
        HandleLifecycle = handleLifecycle,
        JsonOptions = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LspJsonSerializerContext.Default,
        },
    };

    [TestMethod]
    public async Task TryValidateLifecycleCoversAllStatesAndHandleLifecycleDisabled()
    {
        LanguageServerLifecycle disabled = new(CreateOptions(handleLifecycle: false));
        Assert.IsTrue(disabled.TryValidateLifecycle("textDocument/hover", new JsonRpcId(1), out var err));
        Assert.IsNull(err);
        disabled.MarkExited();
        Assert.IsFalse(disabled.TryValidateLifecycle("textDocument/hover", new JsonRpcId(1), out err));
        Assert.IsNotNull(err);
        Assert.IsFalse(disabled.TryValidateLifecycle("textDocument/didOpen", null, out err));
        Assert.IsNull(err);

        LanguageServerLifecycle lifecycle = new(CreateOptions());
        // Uninitialized notifications
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Notification.Exit, null, out _));
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Notification.Cancel, null, out _));
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Notification.SetTrace, null, out _));
        Assert.IsFalse(lifecycle.TryValidateLifecycle("textDocument/didOpen", null, out _));
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Request.Initialize, new JsonRpcId(1), out _));

        // Complete initialize with trace=messages
        InitializeCompletedEventArgs? initCompletedArgs = null;
        TraceChangedEventArgs? traceArgs = null;
        lifecycle.InitializeCompleted += (_, e) => initCompletedArgs = e;
        lifecycle.TraceChanged += (_, e) => traceArgs = e;

        JsonRpcRequest initReq = JsonRpcRequest.Create(
            LspMethods.Request.Initialize,
            new JsonRpcId(1),
            new JsonRpcParams(new Dictionary<string, JsonElement>
            {
                ["processId"] = JsonElement.Parse("1"),
                ["rootUri"] = JsonElement.Parse("null"),
                ["capabilities"] = JsonElement.Parse("{}"),
                ["trace"] = JsonElement.Parse("\"messages\""),
            }));
        JsonRpcContext initCtx = new(initReq, TestContext.CancellationToken);
        await lifecycle.HandleInitializeAsync(initCtx);

        Assert.IsNotNull(initCompletedArgs);
        Assert.AreEqual("LifecycleTest", initCompletedArgs.InitializeResult.ServerInfo!.Name);
        Assert.IsNotNull(traceArgs);
        Assert.AreEqual(TraceValue.Messages, traceArgs.Value);

        // InitializeCompleted notifications
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Notification.Initialized, null, out _));
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Notification.Progress, null, out _));
        Assert.IsFalse(lifecycle.TryValidateLifecycle("textDocument/didOpen", null, out _));

        // Initialized state
        InitializedEventArgs? initializedArgs = null;
        lifecycle.Initialized += (_, e) => initializedArgs = e;
        JsonRpcContext initializedCtx = new(
            JsonRpcRequest.CreateNotification(LspMethods.Notification.Initialized, new JsonRpcParams([JsonElement.Parse("1")])),
            TestContext.CancellationToken);
        await lifecycle.HandleInitializedAsync(initializedCtx);
        Assert.IsNotNull(initializedArgs);
        Assert.IsNotNull(initializedArgs.InitializeParams);
        Assert.IsNotNull(initializedArgs.InitializedParams);

        Assert.IsFalse(lifecycle.TryValidateLifecycle(LspMethods.Notification.Initialized, null, out _));
        Assert.IsTrue(lifecycle.TryValidateLifecycle("textDocument/didOpen", null, out _));
        Assert.IsFalse(lifecycle.TryValidateLifecycle(LspMethods.Request.Initialize, new JsonRpcId(2), out err));
        Assert.IsNotNull(err);
        Assert.IsTrue(lifecycle.TryValidateLifecycle("textDocument/hover", new JsonRpcId(3), out _));

        // Shutdown state
        JsonRpcContext shutdownCtx = new(JsonRpcRequest.Create(LspMethods.Request.Shutdown, new JsonRpcId(4)), TestContext.CancellationToken);
        await lifecycle.HandleShutdownAsync(shutdownCtx);
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Notification.Exit, null, out _));
        Assert.IsTrue(lifecycle.TryValidateLifecycle(LspMethods.Notification.Cancel, null, out _));
        Assert.IsFalse(lifecycle.TryValidateLifecycle("textDocument/didOpen", null, out _));
        Assert.IsFalse(lifecycle.TryValidateLifecycle("textDocument/hover", new JsonRpcId(5), out err));
        Assert.IsNotNull(err);

        // MarkExited idempotency & TryBeginDispose idempotency
        Assert.IsTrue(lifecycle.MarkExited());
        Assert.IsFalse(lifecycle.MarkExited());
        Assert.IsTrue(lifecycle.TryBeginDispose());
        Assert.IsFalse(lifecycle.TryBeginDispose());
    }

    [TestMethod]
    public async Task HandlersRejectInvalidInputsAndRollBackOnCancellation()
    {
        LanguageServerLifecycle lifecycle = new(CreateOptions());

        // Initialize as notification (no id) -> no-op
        JsonRpcContext notifInit = new(JsonRpcRequest.CreateNotification(LspMethods.Request.Initialize), TestContext.CancellationToken);
        await lifecycle.HandleInitializeAsync(notifInit);
        Assert.AreEqual(LanguageServerState.Uninitialized, lifecycle.State);

        // Invalid params (array instead of object) -> rollback + InvalidParams
        JsonRpcContext badInit = new(
            JsonRpcRequest.Create(LspMethods.Request.Initialize, new JsonRpcId(1), new JsonRpcParams([JsonElement.Parse("1")])),
            TestContext.CancellationToken);
        await lifecycle.HandleInitializeAsync(badInit);
        Assert.AreEqual(LanguageServerState.Uninitialized, lifecycle.State);
        Assert.AreEqual(JsonRpcErrorCode.InvalidParams, badInit.Response!.Error!.Code);

        // Cancelled token during initialize -> rollback + OperationCanceledException
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        JsonRpcContext cancelInit = new(
            JsonRpcRequest.Create(
                LspMethods.Request.Initialize,
                new JsonRpcId(2),
                new JsonRpcParams(new Dictionary<string, JsonElement>
                {
                    ["processId"] = JsonElement.Parse("1"),
                    ["capabilities"] = JsonElement.Parse("{}"),
                })),
            cts.Token);
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => lifecycle.HandleInitializeAsync(cancelInit));
        Assert.AreEqual(LanguageServerState.Uninitialized, lifecycle.State);

        // Initialized in wrong state with id -> InvalidRequest
        JsonRpcContext earlyInitialized = new(
            JsonRpcRequest.Create(LspMethods.Notification.Initialized, new JsonRpcId(3)),
            TestContext.CancellationToken);
        await lifecycle.HandleInitializedAsync(earlyInitialized);
        Assert.AreEqual(JsonRpcErrorCode.InvalidRequest, earlyInitialized.Response!.Error!.Code);

        // Shutdown as notification -> no-op; as request before init -> ServerNotInitialized
        JsonRpcContext shutdownNotif = new(JsonRpcRequest.CreateNotification(LspMethods.Request.Shutdown), TestContext.CancellationToken);
        await lifecycle.HandleShutdownAsync(shutdownNotif);
        JsonRpcContext earlyShutdown = new(JsonRpcRequest.Create(LspMethods.Request.Shutdown, new JsonRpcId(4)), TestContext.CancellationToken);
        await lifecycle.HandleShutdownAsync(earlyShutdown);
        Assert.AreEqual((JsonRpcErrorCode)(int)ErrorCodes.ServerNotInitialized, earlyShutdown.Response!.Error!.Code);

        // Duplicate initialize after init -> InvalidRequest
        JsonRpcContext goodInit = new(
            JsonRpcRequest.Create(
                LspMethods.Request.Initialize,
                new JsonRpcId(5),
                new JsonRpcParams(new Dictionary<string, JsonElement>
                {
                    ["processId"] = JsonElement.Parse("1"),
                    ["capabilities"] = JsonElement.Parse("{}"),
                })),
            TestContext.CancellationToken);
        await lifecycle.HandleInitializeAsync(goodInit);

        JsonRpcContext dupInit = new(JsonRpcRequest.Create(LspMethods.Request.Initialize, new JsonRpcId(6)), TestContext.CancellationToken);
        await lifecycle.HandleInitializeAsync(dupInit);
        Assert.AreEqual(JsonRpcErrorCode.InvalidRequest, dupInit.Response!.Error!.Code);

        // Shutdown -> duplicate shutdown -> Exited -> shutdown after exit
        await lifecycle.HandleShutdownAsync(new JsonRpcContext(JsonRpcRequest.Create(LspMethods.Request.Shutdown, new JsonRpcId(7)), TestContext.CancellationToken));
        JsonRpcContext dupShutdown = new(JsonRpcRequest.Create(LspMethods.Request.Shutdown, new JsonRpcId(8)), TestContext.CancellationToken);
        await lifecycle.HandleShutdownAsync(dupShutdown);
        Assert.AreEqual(JsonRpcErrorCode.InvalidRequest, dupShutdown.Response!.Error!.Code);

        lifecycle.MarkExited();
        JsonRpcContext exitedShutdown = new(JsonRpcRequest.Create(LspMethods.Request.Shutdown, new JsonRpcId(9)), TestContext.CancellationToken);
        await lifecycle.HandleShutdownAsync(exitedShutdown);
        Assert.AreEqual(JsonRpcErrorCode.InvalidRequest, exitedShutdown.Response!.Error!.Code);

        // HandleSetTraceAsync with invalid/omitted params -> no crash
        await lifecycle.HandleSetTraceAsync(new JsonRpcContext(
            JsonRpcRequest.CreateNotification(LspMethods.Notification.SetTrace, new JsonRpcParams([JsonElement.Parse("123")])),
            TestContext.CancellationToken));
        await lifecycle.HandleSetTraceAsync(new JsonRpcContext(
            JsonRpcRequest.CreateNotification(LspMethods.Notification.SetTrace),
            TestContext.CancellationToken));
    }
}