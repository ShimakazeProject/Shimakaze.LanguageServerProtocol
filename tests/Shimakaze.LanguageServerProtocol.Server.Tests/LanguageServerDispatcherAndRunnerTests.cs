using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Window;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class LanguageServerDispatcherAndRunnerTests
{
    public TestContext TestContext { get; set; } = null!;

    private static LanguageServerOptions CreateOptions(
        Func<string, CancellationToken, ValueTask>? sender = null,
        bool handleLifecycle = true,
        bool supportCancellation = true) => new()
        {
            ServerName = "DispatcherTest",
            HandleLifecycle = handleLifecycle,
            SupportCancellation = supportCancellation,
            JsonOptions = new(JsonSerializerDefaults.Web)
            {
                TypeInfoResolver = LspJsonSerializerContext.Default,
            },
            MessageSender = sender,
        };

    [TestMethod]
    public async Task DispatchCoversBatchingInvalidMessagesAndCancelVariants()
    {
        CancellationToken ct = TestContext.CancellationToken;
        await using LanguageServer server = new(CreateOptions(handleLifecycle: false));

        server.AddOrUpdate("echo", c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value, JsonElement.Parse("1"));
            return Task.CompletedTask;
        });
        server.TryAdd("noop", _ => Task.CompletedTask);

        // Empty batch, primitive, invalid object (no method, non-string method, invalid id)
        var emptyBatch = await server.DispatchAsync("[]", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, emptyBatch!.Value.GetProperty("error").GetProperty("code").GetInt32());

        var primitive = await server.DispatchAsync("42", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, primitive!.Value.GetProperty("error").GetProperty("code").GetInt32());

        var noMethod = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1}""", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, noMethod!.Value.GetProperty("error").GetProperty("code").GetInt32());

        var badMethod = await server.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":123}""", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, badMethod!.Value.GetProperty("error").GetProperty("code").GetInt32());

        var badId = await server.DispatchAsync("""{"jsonrpc":"2.0","id":{},"method":"echo"}""", ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, badId!.Value.GetProperty("error").GetProperty("code").GetInt32());

        // Batch with 0 responses, 1 response, 2+ responses, and non-object element
        Assert.IsNull(await server.DispatchAsync("""[{"jsonrpc":"2.0","method":"noop"}]""", ct));

        var singleBatch = await server.DispatchAsync("""[{"jsonrpc":"2.0","id":1,"method":"echo"},{"jsonrpc":"2.0","method":"noop"}]""", ct);
        Assert.AreEqual(JsonValueKind.Object, singleBatch!.Value.ValueKind);

        var multiBatch = await server.DispatchAsync("""[{"jsonrpc":"2.0","id":1,"method":"echo"},{"jsonrpc":"2.0","id":2,"method":"echo"},123]""", ct);
        Assert.AreEqual(JsonValueKind.Array, multiBatch!.Value.ValueKind);
        Assert.AreEqual(3, multiBatch.Value.GetArrayLength());

        // $/cancelRequest variants: string id, malformed params, omitted params
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":"str-id"}}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"$/cancelRequest","params":[1,2]}""", ct);
        await server.DispatchAsync("""{"jsonrpc":"2.0","method":"$/cancelRequest"}""", ct);

        Assert.IsTrue(server.Remove("echo"));
    }

    [TestMethod]
    public async Task ServerWithoutLifecycleOrCancellationAndFacadePropertiesWork()
    {
        CancellationToken ct = TestContext.CancellationToken;
        using LanguageServer defaultServer = new();
        Assert.AreEqual(LanguageServerState.Uninitialized, defaultServer.State);

        JsonSerializerOptions customOptions = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LspJsonSerializerContext.Default,
        };
        defaultServer.JsonOptions = customOptions;
        Assert.AreSame(customOptions, defaultServer.JsonOptions);

        // Subscribe and unsubscribe all events to exercise remove accessors
        static void H1(object? _1, InitializeCompletedEventArgs _2) { }
        static void H2(object? _1, InitializedEventArgs _2) { }
        static void H3(object? _1, EventArgs _2) { }
        static void H4(object? _1, EventArgs _2) { }
        static void H5(object? _1, TraceChangedEventArgs _2) { }
        static void H6(object? _1, UnmatchedResponseEventArgs _2) { }
        defaultServer.InitializeCompleted += H1;
        defaultServer.InitializeCompleted -= H1;
        defaultServer.Initialized += H2;
        defaultServer.Initialized -= H2;
        defaultServer.ShutdownRequested += H3;
        defaultServer.ShutdownRequested -= H3;
        defaultServer.ExitRequested += H4;
        defaultServer.ExitRequested -= H4;
        defaultServer.TraceChanged += H5;
        defaultServer.TraceChanged -= H5;
        defaultServer.UnmatchedResponseReceived += H6;
        defaultServer.UnmatchedResponseReceived -= H6;

        // Server with both HandleLifecycle=false and SupportCancellation=false
        await using LanguageServer rawServer = new(CreateOptions(handleLifecycle: false, supportCancellation: false));
        rawServer.TryAdd("ping", c =>
        {
            c.Response = JsonRpcResponse.Success(c.Request.Id!.Value, JsonElement.Parse("\"pong\""));
            return Task.CompletedTask;
        });

        var reply = await rawServer.DispatchAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", ct);
        Assert.AreEqual("pong", reply!.Value.GetProperty("result").GetString());
    }

    [TestMethod]
    public async Task ExtensionsAsyncNotificationMethodsAndWorkDoneProgressCreateWork()
    {
        CancellationToken ct = TestContext.CancellationToken;
        List<string> sent = [];
        LanguageServer? serverRef = null;
        LanguageServer server = new(CreateOptions(async (json, token) =>
        {
            sent.Add(json);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("id", out var idElem))
            {
                string idText = idElem.GetRawText();
                await serverRef!.DispatchAsync($$"""{"jsonrpc":"2.0","id":{{idText}},"result":null}""", token);
            }
        }));
        serverRef = server;

        await using (server)
        {
            await server.SendShowMessageAsync(MessageType.Info, "s", ct);
            await server.SendLogMessageAsync(MessageType.Log, "l", ct);
            await server.SendPublishDiagnosticsAsync("file:///x.cs", [], 1, ct);
            await server.SendTraceMessageAsync("t", "v", ct);

            var progress = await server.CreateWorkDoneProgressAsync(ct);
            await progress.Begin("Work");
            await progress.Report("Half", 50);
            await progress.End("Done");
        }

        Assert.HasCount(8, sent);
        Assert.Contains("window/showMessage", sent[0]);
        Assert.Contains("window/logMessage", sent[1]);
        Assert.Contains("textDocument/publishDiagnostics", sent[2]);
        Assert.Contains("$/logTrace", sent[3]);
        Assert.Contains("window/workDoneProgress/create", sent[4]);
        Assert.Contains("$/progress", sent[5]);
        Assert.Contains("$/progress", sent[6]);
        Assert.Contains("$/progress", sent[7]);
    }

    [TestMethod]
    [SuppressMessage("IDisposableAnalyzers", "IDISP016:Don't use disposed instance", Justification = "Testing runner behavior after explicit Dispose")]
    [SuppressMessage("IDisposableAnalyzers", "IDISP017:Prefer using", Justification = "Testing explicit Dispose call on runner")]
    public async Task RunnerCoversCancellationAlreadyDisposedAndDirectDispose()
    {
        CancellationToken ct = TestContext.CancellationToken;
        var options = CreateOptions();
        LanguageServerLifecycle lifecycle = new(options);
        PendingTaskTracker pending = new();
        RequestCancellationTracker cancellation = new();
        LanguageServerConnection connection = new(options, new DelegateMessageSender(options), lifecycle, pending);

        await using LanguageServerRunner runner = new(lifecycle, connection, cancellation, pending);
        using CancellationTokenSource runCts = new();
        Task runTask = runner.RunAsync(runCts.Token);
        await runCts.CancelAsync();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => runTask.WaitAsync(TimeSpan.FromSeconds(30), ct));

        runner.Dispose();
        bool created = runner.TryCreateDispatchCancellationTokenSource(ct, out var linkedCts);
        using (linkedCts)
            Assert.IsFalse(created);

        // RunAsync when already disposed returns immediately
        await runner.RunAsync(ct);
    }

    [TestMethod]
    public async Task DispatcherHandlesRunnerRefusingDispatchCts()
    {
        CancellationToken ct = TestContext.CancellationToken;
        var options = CreateOptions(handleLifecycle: false);
        LanguageServerLifecycle lifecycle = new(options);
        PendingTaskTracker pending = new();
        RequestCancellationTracker cancellation = new();
        LanguageServerConnection connection = new(options, new DelegateMessageSender(options), lifecycle, pending);
        await using LanguageServerRunner runner = new(lifecycle, connection, cancellation, pending);

        LanguageServerDispatcher dispatcher = new(options, lifecycle, cancellation, connection, runner, pending);
        runner.Shutdown();

        var reqReply = await dispatcher.DispatchAsync(
            JsonElement.Parse("""{"jsonrpc":"2.0","id":1,"method":"ping"}"""),
            (_, _) => new ValueTask<JsonElement?>((JsonElement?)null),
            ct);
        Assert.AreEqual((int)JsonRpcErrorCode.InvalidRequest, reqReply!.Value.GetProperty("error").GetProperty("code").GetInt32());
    }
}