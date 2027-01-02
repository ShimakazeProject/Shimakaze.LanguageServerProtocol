using System.Collections.Concurrent;
using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.LanguageServerProtocol.Model;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class LanguageServerConnectionTests
{
    public TestContext TestContext { get; set; } = null!;

    private static LanguageServerOptions CreateOptions(Func<string, CancellationToken, ValueTask>? sender = null) => new()
    {
        JsonOptions = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LspJsonSerializerContext.Default,
        },
        MessageSender = sender,
    };

    [TestMethod]
    public async Task SendNotificationCoversPendingTrackingAndParamConversions()
    {
        TaskCompletionSource sendGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentBag<string> sent = [];
        var options = CreateOptions(async (msg, _) =>
        {
            await sendGate.Task;
            sent.Add(msg);
        });

        DelegateMessageSender sender = new(options);
        LanguageServerLifecycle lifecycle = new(options);
        PendingTaskTracker pending = new();
        LanguageServerConnection connection = new(options, sender, lifecycle, pending);

        connection.SendNotification<object?>("n/null", null);
        connection.SendNotification("n/omitted", JsonRpcParams.Omitted);
        connection.SendNotification("n/rpcParams", new JsonRpcParams([JsonElement.Parse("1")]));
        connection.SendNotification("n/elemArray", JsonElement.Parse("[1,2]"));
        connection.SendNotification("n/elemObj", JsonElement.Parse("{\"a\":1}"));
        connection.SendNotification("n/elemNull", JsonElement.Parse("null"));
        connection.SendNotification("n/elemUndef", default(JsonElement));

        Assert.ThrowsExactly<ArgumentException>(() => connection.SendNotification("n/primitive", JsonElement.Parse("42")));

        sendGate.SetResult();
        await pending.WaitForCompletionAsync(TestContext.CancellationToken);

        Assert.HasCount(7, sent);
        Assert.Contains(m => m.Contains("[1,2]", StringComparison.Ordinal), sent);
        Assert.Contains(m => m.Contains("\"a\":1", StringComparison.Ordinal), sent);
    }

    [TestMethod]
    public async Task SendRequestAsyncHandlesJsonElementNullResultCancellationAndTermination()
    {
        List<string> sent = [];
        LanguageServerConnection? connRef = null;
        var options = CreateOptions((msg, _) =>
        {
            sent.Add(msg);
            using var doc = JsonDocument.Parse(msg);
            if (!doc.RootElement.TryGetProperty("id", out var idElem))
                return default;

            string method = doc.RootElement.GetProperty("method").GetString()!;
            string idText = idElem.GetRawText();
            if (method == "req/elem")
                connRef!.TryHandleInboundResponse(JsonElement.Parse($$$"""{"jsonrpc":"2.0","id":{{{idText}}},"result":{"k":1}}"""));
            else if (method == "req/null")
                connRef!.TryHandleInboundResponse(JsonElement.Parse($$"""{"jsonrpc":"2.0","id":{{idText}},"result":null}"""));

            return default;
        });

        LanguageServerLifecycle lifecycle = new(options);
        PendingTaskTracker pending = new();
        LanguageServerConnection connection = new(options, new DelegateMessageSender(options), lifecycle, pending);
        connRef = connection;

        var elemResult = await connection.SendRequestAsync<JsonElement, object?>("req/elem", null, TestContext.CancellationToken);
        Assert.AreEqual(1, elemResult.GetProperty("k").GetInt32());

        string? nullResult = await connection.SendRequestAsync<string, object?>("req/null", null, TestContext.CancellationToken);
        Assert.IsNull(nullResult);

        // Cancel while waiting sends outbound $/cancelRequest
        using CancellationTokenSource cts = new();
        Task<string?> pendingTask = connection.SendRequestAsync<string, object?>("req/hang", null, cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => pendingTask);
        Assert.Contains(m => m.Contains("$/cancelRequest", StringComparison.Ordinal), sent);

        // Cancel when outbound cancel notification throws does not mask OperationCanceledException
        bool firstSend = true;
        options.MessageSender = (_, _) =>
        {
            if (firstSend)
            {
                firstSend = false;
                return default;
            }
            throw new IOException("cancel send failed");
        };
        using CancellationTokenSource cts2 = new();
        Task<string?> pendingTask2 = connection.SendRequestAsync<string, object?>("req/hang2", null, cts2.Token);
        await cts2.CancelAsync();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => pendingTask2);

        // FailAllPendingRequests completes waiting request with exception
        options.MessageSender = (_, _) => default;
        Task<string?> pendingTask3 = connection.SendRequestAsync<string, object?>("req/failAll", null, TestContext.CancellationToken);
        connection.FailAllPendingRequests(new InvalidOperationException("aborted"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pendingTask3);

        // Exited throws InvalidOperationException; Disposed throws ObjectDisposedException
        lifecycle.MarkExited();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => connection.SendRequestAsync<string, object?>("req/afterExit", null, TestContext.CancellationToken));

        lifecycle.TryBeginDispose();
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
            () => connection.SendRequestAsync<string, object?>("req/afterDispose", null, TestContext.CancellationToken));
    }

    [TestMethod]
    public void TryHandleInboundResponseHandlesMalformedAndUnmatchedResponses()
    {
        var options = CreateOptions();
        LanguageServerConnection connection = new(options, new DelegateMessageSender(options), new LanguageServerLifecycle(options), new PendingTaskTracker());

        List<JsonRpcResponse> unmatched = [];
        connection.UnmatchedResponseReceived += (_, e) => unmatched.Add(e.Response);

        // Neither result nor error -> false
        Assert.IsFalse(connection.TryHandleInboundResponse(JsonElement.Parse("""{"jsonrpc":"2.0","id":1}""")));

        // Missing id, both result & error, invalid id -> true (swallowed)
        Assert.IsTrue(connection.TryHandleInboundResponse(JsonElement.Parse("""{"jsonrpc":"2.0","result":1}""")));
        Assert.IsTrue(connection.TryHandleInboundResponse(JsonElement.Parse("""{"jsonrpc":"2.0","id":1,"result":1,"error":{"code":-1,"message":"x"}}""")));
        Assert.IsTrue(connection.TryHandleInboundResponse(JsonElement.Parse("""{"jsonrpc":"2.0","id":{},"result":1}""")));
        Assert.IsEmpty(unmatched);

        // Malformed error object -> falls back to InternalError and raises UnmatchedResponseReceived
        Assert.IsTrue(connection.TryHandleInboundResponse(JsonElement.Parse("""{"jsonrpc":"2.0","id":55,"error":123}""")));
        Assert.HasCount(1, unmatched);
        Assert.AreEqual(JsonRpcErrorCode.InternalError, unmatched[0].Error!.Code);
    }
}