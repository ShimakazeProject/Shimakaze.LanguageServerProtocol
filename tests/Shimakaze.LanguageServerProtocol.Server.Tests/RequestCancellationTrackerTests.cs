using System.Diagnostics.CodeAnalysis;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class RequestCancellationTrackerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [SuppressMessage("IDisposableAnalyzers", "IDISP016:Don't use disposed instance", Justification = "Testing idempotent handle disposal")]
    [SuppressMessage("IDisposableAnalyzers", "IDISP017:Prefer using", Justification = "Testing explicit double Dispose call")]
    public void NullIdReturnsPassThroughHandleAndNotFound()
    {
        RequestCancellationTracker tracker = new();
        using var handle = tracker.BeginRequest(JsonRpcId.Null, TestContext.CancellationToken);

        Assert.AreEqual(TestContext.CancellationToken, handle.Token);
        Assert.AreEqual(CancelRequestResult.NotFound, tracker.CancelRequest(JsonRpcId.Null));

        // Double dispose is safe
        handle.Dispose();
        handle.Dispose();
    }

    [TestMethod]
    public void CancelAllCancelsAllTrackedRequests()
    {
        RequestCancellationTracker tracker = new();
        using var h1 = tracker.BeginRequest(new JsonRpcId(1), TestContext.CancellationToken);
        using var h2 = tracker.BeginRequest(new JsonRpcId("two"), TestContext.CancellationToken);

        tracker.CancelAll();

        Assert.IsTrue(h1.Token.IsCancellationRequested);
        Assert.IsTrue(h2.Token.IsCancellationRequested);
        Assert.AreEqual(CancelRequestResult.AlreadyCancelled, tracker.CancelRequest(new JsonRpcId(1)));
    }

    [TestMethod]
    public void DisposeDuringCancelCallbackDefersCtsDisposalSafely()
    {
        RequestCancellationTracker tracker = new();
        RequestCancellationHandle? handle = null;
        handle = tracker.BeginRequest(new JsonRpcId(7), TestContext.CancellationToken);

        using var reg = handle.Token.Register(() => handle.Dispose());
        var result = tracker.CancelRequest(new JsonRpcId(7));

        Assert.AreEqual(CancelRequestResult.Cancelled, result);
        Assert.AreEqual(CancelRequestResult.NotFound, tracker.CancelRequest(new JsonRpcId(7)));
    }

    [TestMethod]
    public async Task WrapHandlerPassesNotificationsThroughAndRethrowsParentCancellation()
    {
        RequestCancellationTracker tracker = new();
        bool notificationCalled = false;

        var wrappedNotification = tracker.WrapHandler(_ =>
        {
            notificationCalled = true;
            return Task.CompletedTask;
        });

        JsonRpcContext notifContext = new(JsonRpcRequest.CreateNotification("n"), TestContext.CancellationToken);
        await wrappedNotification(notifContext);
        Assert.IsTrue(notificationCalled);

        using CancellationTokenSource parentCts = new();
        var wrappedRequest = tracker.WrapHandler(async ctx =>
        {
            await parentCts.CancelAsync();
            ctx.CancellationToken.ThrowIfCancellationRequested();
        });

        JsonRpcContext reqContext = new(JsonRpcRequest.Create("r", new JsonRpcId(1)), parentCts.Token);
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => wrappedRequest(reqContext));
    }
}