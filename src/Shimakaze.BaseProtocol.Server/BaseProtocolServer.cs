using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading.Channels;

using Shimakaze.BaseProtocol.Model;

namespace Shimakaze.BaseProtocol.Server;

/// <summary>
/// A BaseProtocol server that runs a read loop in <see cref="RunAsync"/> and dispatches
/// incoming messages to subscribers through <see cref="MessageReceived"/>. Outgoing messages
/// are queued via <see cref="PostMessage"/> into an unbounded channel and written to the
/// output pipe by a dedicated writer task, so senders never block.
/// </summary>
public sealed class BaseProtocolServer(PipeReader input, PipeWriter output) : IDisposable
{
    /// <summary>
    /// The length of the header terminator, <c>\r\n\r\n</c>.
    /// </summary>
    private const int HeaderTerminatorLength = 4;

    /// <summary>
    /// The default Content-Type used when constructing outgoing messages.
    /// </summary>
    public const string DefaultContentType = "application/json";

    private readonly Channel<BaseProtocolMessage> _messages = Channel.CreateUnbounded<BaseProtocolMessage>(new UnboundedChannelOptions
    {
        SingleReader = true,
    });

    /// <summary>
    /// Raised on the read loop for every message received from the input pipe.
    /// </summary>
    public event Action<BaseProtocolMessage>? MessageReceived;

    /// <summary>
    /// Queues a message to be written to the output pipe by the writer task.
    /// </summary>
    /// <param name="message">The message to send.</param>
    public void PostMessage(BaseProtocolMessage message) => _messages.Writer.TryWrite(message);

    /// <summary>
    /// Runs the server until the peer closes the stream or cancellation is requested.
    /// The read loop raises <see cref="MessageReceived"/> for each message, while the writer
    /// task flushes the message queue to the output pipe. Messages queued before the read loop
    /// ends are drained before the returned task completes.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the server stops.</returns>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var writerTask = WriteLoopAsync(cancellationToken);

        Exception? error = null;
        try
        {
            while (true)
            {
                var message = await ReadMessageAsync(cancellationToken).ConfigureAwait(false);
                if (message is null)
                    break;

                MessageReceived?.Invoke(message);
            }
        }
        catch (Exception exception)
        {
            error = exception;
        }
        finally
        {
            _messages.Writer.TryComplete();
        }

        await writerTask.ConfigureAwait(false);
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    /// <summary>
    /// Releases the resources held by the server by completing the message queue.
    /// </summary>
    public void Dispose() => _messages.Writer.TryComplete();

    /// <summary>
    /// Drains the message queue and writes each message to the output pipe.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the queue is drained or cancelled.</returns>
    private async Task WriteLoopAsync(CancellationToken cancellationToken)
    {
        await foreach (var message in _messages.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            foreach (var header in message.Header.Headers)
                await output.WriteAsync(Encoding.UTF8.GetBytes($"{header.Key}: {header.Value}\r\n"), cancellationToken);

            output.Write("\r\n"u8);
            if (!message.Body.IsEmpty)
                await output.WriteAsync(message.Body, cancellationToken);

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the next message from the input pipe, or returns <see langword="null"/> when
    /// the peer closes the stream cleanly between messages.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The next message, or <see langword="null"/> at the end of the stream.</returns>
    /// <exception cref="EndOfStreamException">The stream ended in the middle of a message.</exception>
    private async ValueTask<BaseProtocolMessage?> ReadMessageAsync(CancellationToken cancellationToken)
    {
        if (await ReadHeaderAsync(cancellationToken).ConfigureAwait(false) is not { } header)
            return null;

        byte[] body = await ReadBodyAsync(header.ContentLength, cancellationToken).ConfigureAwait(false);
        return new BaseProtocolMessage(header, body);
    }

    /// <summary>
    /// Reads the header section of a message, terminated by <c>\r\n\r\n</c>.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The parsed header, or <see langword="null"/> at the end of the stream.</returns>
    private async ValueTask<BaseProtocolHeader?> ReadHeaderAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var result = await input.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsCanceled)
            {
                input.CancelPendingRead();
                throw new OperationCanceledException(cancellationToken);
            }

            var buffer = result.Buffer;
            if (TryFindHeaderEnd(buffer, out long headerLength))
            {
                string headerText = Encoding.UTF8.GetString(buffer.Slice(buffer.Start, headerLength));
                input.AdvanceTo(buffer.GetPosition(headerLength + HeaderTerminatorLength));
                return BaseProtocolHeader.Parse(headerText);
            }

            if (result.IsCompleted)
            {
                input.AdvanceTo(buffer.Start, buffer.End);
                return buffer.IsEmpty ? null : throw new EndOfStreamException("Unexpected end of stream while reading message header");
            }

            input.AdvanceTo(buffer.Start, buffer.End);
        }
    }

    /// <summary>
    /// Reads exactly <paramref name="length"/> bytes of the message body.
    /// </summary>
    /// <param name="length">The number of body bytes to read.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The message body.</returns>
    private async ValueTask<byte[]> ReadBodyAsync(long length, CancellationToken cancellationToken)
    {
        if (length == 0)
        {
            return [];
        }

        if (length > int.MaxValue)
        {
            throw new InvalidDataException($"Message body is too large: {length} bytes");
        }

        byte[] body = new byte[length];
        long copied = 0;
        while (copied < length)
        {
            var result = await input.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsCanceled)
            {
                input.CancelPendingRead();
                throw new OperationCanceledException(cancellationToken);
            }

            var buffer = result.Buffer;
            if (buffer.IsEmpty && result.IsCompleted)
            {
                throw new EndOfStreamException("Unexpected end of stream while reading message body");
            }

            long available = Math.Min(buffer.Length, length - copied);
            buffer.Slice(0, available).CopyTo(body.AsSpan((int)copied));
            copied += available;
            input.AdvanceTo(buffer.GetPosition(available));
        }

        return body;
    }

    /// <summary>
    /// Searches the buffer for the header terminator <c>\r\n\r\n</c>.
    /// </summary>
    /// <param name="buffer">The unread buffer.</param>
    /// <param name="headerLength">The length of the header section, excluding the terminator.</param>
    /// <returns><see langword="true"/> when the terminator is found.</returns>
    private static bool TryFindHeaderEnd(ReadOnlySequence<byte> buffer, out long headerLength)
    {
        var position = buffer.PositionOf((byte)'\r');
        while (position is not null)
        {
            var tail = buffer.Slice(position.Value);
            if (tail.Length >= HeaderTerminatorLength)
            {
                byte[] terminator = tail.Slice(0, HeaderTerminatorLength).ToArray();
                if (terminator[0] == (byte)'\r' &&
                    terminator[1] == (byte)'\n' &&
                    terminator[2] == (byte)'\r' &&
                    terminator[3] == (byte)'\n')
                {
                    headerLength = buffer.Slice(buffer.Start, position.Value).Length;
                    return true;
                }
            }

            position = tail.Slice(1).PositionOf((byte)'\r');
        }

        headerLength = 0;
        return false;
    }
}
