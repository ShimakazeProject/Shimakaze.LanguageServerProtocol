namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Sends serialized JSON-RPC messages from the language server to the client transport.
/// </summary>
public interface IMessageSender
{
    /// <summary>
    /// Asynchronously sends a serialized JSON-RPC message to the client.
    /// </summary>
    /// <param name="message">The serialized JSON-RPC message text.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A value task representing the asynchronous send operation.</returns>
    ValueTask SendAsync(string message, CancellationToken cancellationToken = default);
}

/// <summary>
/// An <see cref="IMessageSender"/> implementation backed by either a delegate or <see
/// cref="LanguageServerOptions.MessageSender"/>.
/// </summary>
public sealed class DelegateMessageSender : IMessageSender
{
    private readonly LanguageServerOptions? _options;
    private readonly Func<string, CancellationToken, ValueTask>? _sender;

    /// <summary>
    /// Initializes a new instance of the <see cref="DelegateMessageSender"/> class with a fixed delegate.
    /// </summary>
    /// <param name="sender">The delegate used to send outgoing messages, or <see langword="null"/> for a no-op sender.</param>
    public DelegateMessageSender(Func<string, CancellationToken, ValueTask>? sender)
        => _sender = sender;

    /// <summary>
    /// Initializes a new instance of the <see cref="DelegateMessageSender"/> class that reads
    /// <see cref="LanguageServerOptions.MessageSender"/> dynamically on each send.
    /// </summary>
    /// <param name="options">The server options providing the outgoing message delegate.</param>
    public DelegateMessageSender(LanguageServerOptions options)
        => _options = options;

    /// <inheritdoc/>
    public ValueTask SendAsync(string message, CancellationToken cancellationToken = default)
    {
        var sender = _sender ?? _options?.MessageSender;
        return sender is not null
            ? sender(message, cancellationToken)
            : default;
    }
}