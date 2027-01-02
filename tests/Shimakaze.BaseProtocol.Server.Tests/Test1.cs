using System.Buffers;
using System.IO.Pipelines;
using System.Text;

using Shimakaze.BaseProtocol.Model;

namespace Shimakaze.BaseProtocol.Server.Tests;

[TestClass]
public sealed class BaseProtocolServerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task RunAsyncReadsFramedMessageAndRaisesEvent()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        TaskCompletionSource<BaseProtocolMessage> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MessageReceived += message => received.TrySetResult(message);

        string payload = """{"jsonrpc":"2.0","id":1,"method":"ping"}""";
        byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);
        byte[] frame = Encoding.UTF8.GetBytes($"Content-Length: {payloadBytes.Length}\r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n{payload}");

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);
        await input.Writer.WriteAsync(frame, ct);
        await input.Writer.FlushAsync(ct);

        Task completed = await Task.WhenAny(received.Task, runTask).WaitAsync(TimeSpan.FromSeconds(30), ct);
        if (completed == runTask)
            await runTask;

        var message = await received.Task;
        await input.Writer.CompleteAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);

        Assert.AreEqual(payload, Encoding.UTF8.GetString(message.Body.Span.ToArray()));
    }

    [TestMethod]
    public async Task PostMessageWritesContentLengthHeaderAndBody()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        string payload = """{"jsonrpc":"2.0","id":1,"result":null}""";
        byte[] body = Encoding.UTF8.GetBytes(payload);
        BaseProtocolHeader header = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Length"] = $"{body.Length}",
            ["Content-Type"] = "application/vscode-jsonrpc; charset=utf-8",
        });

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);
        server.PostMessage(new BaseProtocolMessage(header, body));
        await input.Writer.CompleteAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);

        var readResult = await output.Reader.ReadAsync(ct);
        string written = Encoding.UTF8.GetString(readResult.Buffer.ToArray());
        output.Reader.AdvanceTo(readResult.Buffer.End);

        Assert.Contains($"Content-Length: {body.Length}\r\n", written);
        Assert.EndsWith(payload, written);
    }

    [TestMethod]
    public async Task RunAsyncReadsMultipleSplitMessages()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        List<string> received = [];
        TaskCompletionSource allReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MessageReceived += message =>
        {
            received.Add(Encoding.UTF8.GetString(message.Body.Span.ToArray()));
            if (received.Count == 2)
                allReceived.TrySetResult();
        };

        string p1 = """{"jsonrpc":"2.0","id":1,"method":"a"}""";
        string p2 = """{"jsonrpc":"2.0","id":2,"method":"b"}""";
        byte[] b1 = Encoding.UTF8.GetBytes($"Content-Length: {Encoding.UTF8.GetByteCount(p1)}\r\nContent-Type: application/json\r\n\r\n{p1}");
        byte[] b2 = Encoding.UTF8.GetBytes($"Content-Length: {Encoding.UTF8.GetByteCount(p2)}\r\nContent-Type: application/json\r\n\r\n{p2}");
        byte[] combined = [.. b1, .. b2];

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);

        await input.Writer.WriteAsync(combined.AsMemory(0, 12), ct);
        await input.Writer.FlushAsync(ct);
        await input.Writer.WriteAsync(combined.AsMemory(12), ct);
        await input.Writer.FlushAsync(ct);

        await allReceived.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await input.Writer.CompleteAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);

        Assert.HasCount(2, received);
        Assert.AreEqual(p1, received[0]);
        Assert.AreEqual(p2, received[1]);
    }

    [TestMethod]
    public async Task RunAsyncMissingContentLengthThrows()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        byte[] invalid = Encoding.UTF8.GetBytes("Content-Type: application/json\r\n\r\n{}");
        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);

        await input.Writer.WriteAsync(invalid, ct);
        await input.Writer.FlushAsync(ct);

        await Assert.ThrowsExactlyAsync<ArgumentException>(async () => await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct));
    }

    [TestMethod]
    public async Task PostMessageMultipleMessagesWritesInOrder()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        byte[] b1 = Encoding.UTF8.GetBytes("{\"id\":1}");
        byte[] b2 = Encoding.UTF8.GetBytes("{\"id\":2}");
        BaseProtocolHeader h1 = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Length"] = $"{b1.Length}", ["Content-Type"] = "application/json" });
        BaseProtocolHeader h2 = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Length"] = $"{b2.Length}", ["Content-Type"] = "application/json" });

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);
        server.PostMessage(new BaseProtocolMessage(h1, b1));
        server.PostMessage(new BaseProtocolMessage(h2, b2));
        await input.Writer.CompleteAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);

        var readResult = await output.Reader.ReadAsync(ct);
        string written = Encoding.UTF8.GetString(readResult.Buffer.ToArray());
        output.Reader.AdvanceTo(readResult.Buffer.End);

        Assert.IsLessThan(written.IndexOf("{\"id\":2}", StringComparison.Ordinal), written.IndexOf("{\"id\":1}", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task RunAsyncReadsAndWritesZeroLengthBody()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        TaskCompletionSource<BaseProtocolMessage> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MessageReceived += message => received.TrySetResult(message);

        byte[] frame = Encoding.UTF8.GetBytes($"Content-Length: 0\r\nContent-Type: {BaseProtocolServer.DefaultContentType}\r\n\r\n");
        BaseProtocolHeader outHeader = BaseProtocolHeader.Parse($"Content-Length: 0\r\nContent-Type: {BaseProtocolServer.DefaultContentType}");

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);
        await input.Writer.WriteAsync(frame, ct);
        await input.Writer.FlushAsync(ct);

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Assert.IsTrue(message.Body.IsEmpty);

        server.PostMessage(new BaseProtocolMessage(outHeader, ReadOnlyMemory<byte>.Empty));
        await input.Writer.CompleteAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);

        var readResult = await output.Reader.ReadAsync(ct);
        string written = Encoding.UTF8.GetString(readResult.Buffer.ToArray());
        output.Reader.AdvanceTo(readResult.Buffer.End);
        Assert.EndsWith("\r\n\r\n", written);
    }

    [TestMethod]
    public async Task RunAsyncReadsSplitHeaderAndSplitBody()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        TaskCompletionSource<BaseProtocolMessage> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MessageReceived += message => received.TrySetResult(message);

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);

        // Send partial header ending with single \r\n, then rest of header, then body in two chunks.
        await input.Writer.WriteAsync(Encoding.UTF8.GetBytes("Content-Length: 6\r\nContent-Type: application/json\r"), ct);
        await input.Writer.FlushAsync(ct);
        await input.Writer.WriteAsync(Encoding.UTF8.GetBytes("\n\r\nab"), ct);
        await input.Writer.FlushAsync(ct);
        await input.Writer.WriteAsync(Encoding.UTF8.GetBytes("cdef"), ct);
        await input.Writer.FlushAsync(ct);

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await input.Writer.CompleteAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct);

        Assert.AreEqual("abcdef", Encoding.UTF8.GetString(message.Body.Span.ToArray()));
    }

    [TestMethod]
    public async Task RunAsyncThrowsEndOfStreamOnTruncatedHeader()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);

        await input.Writer.WriteAsync(Encoding.UTF8.GetBytes("Content-Length: 5\r\n"), ct);
        await input.Writer.CompleteAsync();

        await Assert.ThrowsExactlyAsync<EndOfStreamException>(async () => await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct));
    }

    [TestMethod]
    public async Task RunAsyncThrowsEndOfStreamOnTruncatedBody()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);

        await input.Writer.WriteAsync(Encoding.UTF8.GetBytes("Content-Length: 10\r\nContent-Type: application/json\r\n\r\nabc"), ct);
        await input.Writer.CompleteAsync();

        await Assert.ThrowsExactlyAsync<EndOfStreamException>(async () => await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct));
    }

    [TestMethod]
    public async Task RunAsyncThrowsInvalidDataWhenBodyExceedsIntMaxValue()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        long tooLarge = (long)int.MaxValue + 1L;
        CancellationToken ct = TestContext.CancellationToken;
        Task runTask = server.RunAsync(ct);

        await input.Writer.WriteAsync(Encoding.UTF8.GetBytes($"Content-Length: {tooLarge}\r\nContent-Type: application/json\r\n\r\n"), ct);
        await input.Writer.FlushAsync(ct);

        await Assert.ThrowsExactlyAsync<InvalidDataException>(async () => await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct));
    }

    [TestMethod]
    public async Task RunAsyncThrowsOperationCanceledWhenReadHeaderPendingReadCanceled()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        CancellationToken ct = TestContext.CancellationToken;
        input.Reader.CancelPendingRead();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () => await server.RunAsync(ct).WaitAsync(TimeSpan.FromSeconds(30), ct));
    }

    [TestMethod]
    public async Task RunAsyncThrowsOperationCanceledWhenReadBodyPendingReadCanceled()
    {
        Pipe input = new();
        Pipe output = new();
        using BaseProtocolServer server = new(input.Reader, output.Writer);

        CancellationToken ct = TestContext.CancellationToken;
        await input.Writer.WriteAsync(Encoding.UTF8.GetBytes("Content-Length: 10\r\nContent-Type: application/json\r\n\r\n"), ct);
        await input.Writer.FlushAsync(ct);

        Task runTask = server.RunAsync(ct);
        await Task.Delay(50, ct);
        input.Reader.CancelPendingRead();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () => await runTask.WaitAsync(TimeSpan.FromSeconds(30), ct));
    }
}