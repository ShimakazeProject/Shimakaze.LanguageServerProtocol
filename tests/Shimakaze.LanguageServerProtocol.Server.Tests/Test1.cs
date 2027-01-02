using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.General;
using Shimakaze.LanguageServerProtocol.Model.Progress;
using Shimakaze.LanguageServerProtocol.Model.Window;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class LanguageServerTests
{
    public TestContext TestContext { get; set; } = null!;

    private static LanguageServerOptions CreateOptions(Func<string, CancellationToken, ValueTask>? sender = null) => new()
    {
        ServerName = "TestServer",
        ServerVersion = "1.0.0",
        JsonOptions = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LspJsonSerializerContext.Default,
        },
        MessageSender = sender,
    };

    [TestMethod]
    public async Task DispatchAsyncBeforeInitializeRejectsBusinessRequest()
    {
        await using LanguageServer server = new(CreateOptions());
        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"textDocument/hover"}""", TestContext.CancellationToken);

        Assert.IsNotNull(reply);
        Assert.AreEqual((int)ErrorCodes.ServerNotInitialized, reply.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task LifecycleInitializeInitializedShutdownExitTransitionsCorrectly()
    {
        CancellationToken ct = TestContext.CancellationToken;
        await using LanguageServer server = new(CreateOptions());
        InitializeParams? captured = null;
        bool initializedRaised = false;
        bool shutdownRaised = false;
        bool exitRaised = false;

        server.InitializeCompleted += (_, e) => captured = e.InitializeParams;
        server.Initialized += (_, _) => initializedRaised = true;
        server.ShutdownRequested += (_, _) => shutdownRaised = true;
        server.ExitRequested += (_, _) => exitRaised = true;

        var initReply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":123,"rootUri":null,"capabilities":{}}}""", ct);
        Assert.IsNotNull(initReply);
        Assert.AreEqual(LanguageServerState.InitializeCompleted, server.State);
        Assert.IsNotNull(captured);
        Assert.IsNotNull(server.InitializeParams);
        Assert.IsFalse(initializedRaised);

        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"initialized","params":{}}""", ct);
        Assert.AreEqual(LanguageServerState.Initialized, server.State);
        Assert.IsTrue(initializedRaised);

        var shutdownReply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"shutdown"}""", ct);
        Assert.IsNotNull(shutdownReply);
        Assert.AreEqual(LanguageServerState.Shutdown, server.State);
        Assert.IsTrue(shutdownRaised);

        var afterShutdown = await server.DispatchAsync("""{"jsonrpc":"2.0","id":3,"method":"textDocument/hover"}""", ct);
        Assert.IsNotNull(afterShutdown);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, afterShutdown.Value.GetProperty("error").GetProperty("code").GetInt32());

        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"exit"}""", ct);
        Assert.AreEqual(LanguageServerState.Exited, server.State);
        Assert.IsTrue(exitRaised);
    }

    [TestMethod]
    public async Task ReservedMethodsCannotBeOverwrittenOrRemoved()
    {
        await using LanguageServer server = new(CreateOptions());
        Assert.IsFalse(server.TryAdd(LspMethods.Request.Initialize, _ => Task.CompletedTask));
        Assert.IsFalse(server.Remove(LspMethods.Request.Initialize));
        Assert.ThrowsExactly<InvalidOperationException>(() => server.AddOrUpdate(LspMethods.Request.Initialize, _ => Task.CompletedTask));
    }

    [TestMethod]
    public async Task SendRequestAsyncCompletesWhenInboundResponseArrives()
    {
        LanguageServer? serverRef = null;
        LanguageServer server = new(CreateOptions(async (json, ct) =>
        {
            using var doc = JsonDocument.Parse(json);
            string id = doc.RootElement.GetProperty("id").GetRawText();
            await serverRef!.DispatchAsync($$"""{"jsonrpc":"2.0","id":{{id}},"result":"ok"}""", ct);
        }));
        serverRef = server;

        await using (server)
        {
            string? result = await server.SendRequestAsync<string, JsonElement>("custom/ping", JsonElement.Parse("{}"), TestContext.CancellationToken);
            Assert.AreEqual("ok", result);
        }
    }

    [TestMethod]
    public async Task DuplicateInitializeAndShutdownBeforeInitializeAreRejected()
    {
        CancellationToken ct = TestContext.CancellationToken;
        await using LanguageServer server = new(CreateOptions());

        var earlyShutdown = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"shutdown"}""", ct);
        Assert.AreEqual((int)ErrorCodes.ServerNotInitialized, earlyShutdown!.Value.GetProperty("error").GetProperty("code").GetInt32());

        var invalidInit = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"initialize"}""", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidParams, invalidInit!.Value.GetProperty("error").GetProperty("code").GetInt32());
        Assert.AreEqual(LanguageServerState.Uninitialized, server.State);

        await server.DispatchAsync("""{"jsonrpc":"2.0","id":3,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}""", ct);
        var dupInit = await server.DispatchAsync("""{"jsonrpc":"2.0","id":4,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}""", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, dupInit!.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    public async Task SetTraceRaisesTraceChangedOnlyWhenValueChanges()
    {
        CancellationToken ct = TestContext.CancellationToken;
        await using LanguageServer server = new(CreateOptions());
        int changes = 0;
        server.TraceChanged += (_, _) => changes++;

        await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"initialized","params":{}}""", ct);

        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"$/setTrace","params":{"value":"verbose"}}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"$/setTrace","params":{"value":"verbose"}}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"$/setTrace","params":{"value":"off"}}""", ct);

        Assert.AreEqual(2, changes);
        Assert.AreEqual(TraceValue.Off, server.Trace);
    }

    [TestMethod]
    public async Task UnmatchedResponseRaisesEvent()
    {
        await using LanguageServer server = new(CreateOptions());
        bool raised = false;
        server.UnmatchedResponseReceived += (_, _) => raised = true;

        var reply = await server.DispatchAsync("""{"jsonrpc":"2.0","id":999,"result":"stray"}""", TestContext.CancellationToken);
        Assert.IsNull(reply);
        Assert.IsTrue(raised);
    }

    [TestMethod]
    public async Task WorkDoneProgressEnforcesLifecycleOrder()
    {
        List<ProgressParams> sent = [];
        WorkDoneProgress progress = new(
            "tok",
            new(JsonSerializerDefaults.Web) { TypeInfoResolver = LspJsonSerializerContext.Default },
            p =>
            {
                sent.Add(p);
                return Task.CompletedTask;
            },
            TestContext.CancellationToken);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => progress.Report("early"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => progress.End("early"));

        await progress.Begin("start");
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => progress.Begin("again"));
        await progress.Report("working", 50);
        await progress.End("done");
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => progress.Report("late"));

        Assert.HasCount(3, sent);
    }

    [TestMethod]
    public async Task SendNotificationsViaExtensionsPostsMessages()
    {
        List<string> sent = [];
        await using LanguageServer server = new(CreateOptions((json, _) =>
        {
            sent.Add(json);
            return default;
        }));

        server.SendShowMessage(MessageType.Info, "show");
        server.SendLogMessage(MessageType.Warning, "log");
        server.SendPublishDiagnostics("file:///a.cs", []);
        server.SendTraceMessage("trace");
        await server.WaitForPendingTasksAsync(TestContext.CancellationToken);

        Assert.HasCount(4, sent);
        Assert.Contains("window/showMessage", sent[0]);
        Assert.Contains("window/logMessage", sent[1]);
        Assert.Contains("textDocument/publishDiagnostics", sent[2]);
        Assert.Contains("$/logTrace", sent[3]);
    }

    [TestMethod]
    public async Task RunAsyncCompletesAfterExitNotification()
    {
        CancellationToken ct = TestContext.CancellationToken;
        await using LanguageServer server = new(CreateOptions());
        Task runTask = server.RunAsync(ct);

        await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"initialized","params":{}}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"shutdown"}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"exit"}""", ct);

        await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Assert.AreEqual(LanguageServerState.Exited, server.State);
    }

    [TestMethod]
    public async Task CancelRequestTrackerHandlesUnknownAndDuplicateCancellation()
    {
        RequestCancellationTracker tracker = new();
        Assert.AreEqual(CancelRequestResult.NotFound, tracker.CancelRequest(new JsonRpcId(42)));

        using (var handle = tracker.BeginRequest(new JsonRpcId(1), TestContext.CancellationToken))
        {
            Assert.IsFalse(handle.Token.IsCancellationRequested);
            Assert.AreEqual(CancelRequestResult.Cancelled, tracker.CancelRequest(new JsonRpcId(1)));
            Assert.IsTrue(handle.Token.IsCancellationRequested);
            Assert.AreEqual(CancelRequestResult.AlreadyCancelled, tracker.CancelRequest(new JsonRpcId(1)));
        }

        Assert.AreEqual(CancelRequestResult.NotFound, tracker.CancelRequest(new JsonRpcId(1)));
        await Task.CompletedTask;
    }

    [TestMethod]
    public async Task SendRequestAsyncErrorResponseThrowsJsonRpcException()
    {
        LanguageServer? serverRef = null;
        LanguageServer server = new(CreateOptions(async (json, ct) =>
        {
            using var doc = JsonDocument.Parse(json);
            string id = doc.RootElement.GetProperty("id").GetRawText();
            await serverRef!.DispatchAsync($$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32001,"message":"boom"}}""", ct);
        }));
        serverRef = server;

        await using (server)
        {
            await Assert.ThrowsExactlyAsync<JsonRpcException>(
                () => server.SendRequestAsync<string, JsonElement>("custom/fail", JsonElement.Parse("{}"), TestContext.CancellationToken));
        }
    }

    [TestMethod]
    public async Task SendRequestAsyncWhenSenderThrowsCleansUpPending()
    {
        await using LanguageServer server = new(CreateOptions((_, _) => new ValueTask(Task.FromException(new IOException("pipe broken")))));
        await Assert.ThrowsExactlyAsync<IOException>(
            () => server.SendRequestAsync<string, JsonElement>("custom/ping", JsonElement.Parse("{}"), TestContext.CancellationToken));
    }

    [TestMethod]
    public async Task CancelRequestNotificationCancelsInFlightHandler()
    {
        CancellationToken ct = TestContext.CancellationToken;
        await using LanguageServer server = new(CreateOptions());
        await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"initialized","params":{}}""", ct);

        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.TryAdd("work", async context =>
        {
            started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(10), context.CancellationToken);
        });

        Task<JsonElement?> requestTask = server.DispatchAsync("""{"jsonrpc":"2.0","id":99,"method":"work"}""", ct).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":99}}""", ct);

        var reply = await requestTask.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Assert.IsNotNull(reply);
        Assert.AreEqual((int)LSPErrorCodes.RequestCancelled, reply.Value.GetProperty("error").GetProperty("code").GetInt32());
    }

    [TestMethod]
    [SuppressMessage("IDisposableAnalyzers", "IDISP016:Don't use disposed instance", Justification = "Testing idempotent double Dispose and DisposeAsync behavior")]
    [SuppressMessage("IDisposableAnalyzers", "IDISP017:Prefer using", Justification = "Testing explicit Dispose and DisposeAsync calls")]
    public async Task DoubleDisposeIsSafe()
    {
        LanguageServer server = new(CreateOptions());
        server.Dispose();
        server.Dispose();
        await server.DisposeAsync();
        Assert.AreEqual(LanguageServerState.Exited, server.State);
    }

    [TestMethod]
    public async Task LifecycleRejectsInvalidTransitionsAfterInitializeCompleted()
    {
        CancellationToken ct = TestContext.CancellationToken;
        await using LanguageServer server = new(CreateOptions());
        await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}""", ct);

        var beforeInitialized = await server.DispatchAsync("""{"jsonrpc":"2.0","id":2,"method":"textDocument/hover"}""", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, beforeInitialized!.Value.GetProperty("error").GetProperty("code").GetInt32());

        await server.DispatchAsync("""{"jsonrpc":"2.0","id":3,"method":"shutdown"}""", ct);
        var dupShutdown = await server.DispatchAsync("""{"jsonrpc":"2.0","id":4,"method":"shutdown"}""", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, dupShutdown!.Value.GetProperty("error").GetProperty("code").GetInt32());
    }
}