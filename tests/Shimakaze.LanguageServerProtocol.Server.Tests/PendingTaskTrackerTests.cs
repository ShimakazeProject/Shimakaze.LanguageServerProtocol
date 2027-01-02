using System.Text.Json;

using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Progress;

namespace Shimakaze.LanguageServerProtocol.Server.Tests;

[TestClass]
public sealed class PendingTaskTrackerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task TrackIgnoresCompletedAndDuplicateTasksAndWaitsForPending()
    {
        PendingTaskTracker tracker = new();
        tracker.Track(Task.CompletedTask);

        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        tracker.Track(tcs.Task);
        tracker.Track(tcs.Task); // duplicate

        Task waitTask = tracker.WaitForCompletionAsync(TestContext.CancellationToken);
        Assert.IsFalse(waitTask.IsCompleted);

        tcs.SetResult();
        await waitTask.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);

        // Non-cancellable token path
        TaskCompletionSource tcs2 = new(TaskCreationOptions.RunContinuationsAsynchronously);
        tracker.Track(tcs2.Task);
        Task waitNoCancel = tracker.WaitForCompletionAsync(CancellationToken.None);
        tcs2.SetException(new InvalidOperationException("swallowed in WaitForCompletionAsync"));
        await waitNoCancel.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task WaitForCompletionAsyncHonorsCancellation()
    {
        PendingTaskTracker tracker = new();
        TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        tracker.Track(tcs.Task);

        using CancellationTokenSource preCancelled = new();
        await preCancelled.CancelAsync();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => tracker.WaitForCompletionAsync(preCancelled.Token));

        using CancellationTokenSource liveCancel = new();
        Task waitTask = tracker.WaitForCompletionAsync(liveCancel.Token);
        await liveCancel.CancelAsync();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => waitTask.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken));

        tcs.SetResult();
        await tracker.WaitForCompletionAsync(TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task DelegateMessageSenderSupportsFixedDelegateAndOptions()
    {
        List<string> sent = [];
        DelegateMessageSender fixedSender = new((msg, _) =>
        {
            sent.Add(msg);
            return ValueTask.CompletedTask;
        });
        await fixedSender.SendAsync("hello", TestContext.CancellationToken);

        DelegateMessageSender nullFixed = new((Func<string, CancellationToken, ValueTask>?)null);
        await nullFixed.SendAsync("noop", TestContext.CancellationToken);

        LanguageServerOptions options = new();
        DelegateMessageSender optionsSender = new(options);
        await optionsSender.SendAsync("noop2", TestContext.CancellationToken);

        options.MessageSender = (msg, _) =>
        {
            sent.Add(msg);
            return ValueTask.CompletedTask;
        };
        await optionsSender.SendAsync("world", TestContext.CancellationToken);

        Assert.HasCount(2, sent);
        Assert.AreEqual("hello", sent[0]);
        Assert.AreEqual("world", sent[1]);
    }

    [TestMethod]
    public async Task WorkDoneProgressCoversEndedGuardsAndPreCancelledToken()
    {
        JsonSerializerOptions jsonOptions = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LspJsonSerializerContext.Default,
        };

        List<ProgressParams> sent = [];
        WorkDoneProgress progress = new("p1", jsonOptions, p =>
        {
            sent.Add(p);
            return Task.CompletedTask;
        }, TestContext.CancellationToken);

        await progress.Begin("init", "msg", 10, true);
        await progress.End("done");

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => progress.Begin("again"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => progress.End("again"));
        Assert.HasCount(2, sent);

        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        WorkDoneProgress cancelledProgress = new("p2", jsonOptions, _ => Task.CompletedTask, cts.Token);
        Task beginTask = cancelledProgress.Begin("title");
        Assert.IsTrue(beginTask.IsCanceled);
    }
}