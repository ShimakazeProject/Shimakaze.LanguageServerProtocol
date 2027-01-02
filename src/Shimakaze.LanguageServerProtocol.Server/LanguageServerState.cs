namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Represents the current LSP lifecycle state of a <see cref="LanguageServer"/>.
/// </summary>
public enum LanguageServerState : byte
{
    /// <summary>
    /// The <c>initialize</c> request has not yet been processed.
    /// </summary>
    Uninitialized = 0,

    /// <summary>
    /// The <c>initialize</c> request is currently being processed.
    /// </summary>
    Initializing = 1,

    /// <summary>
    /// The <c>initialize</c> request has completed and the server is awaiting the client
    /// <c>initialized</c> notification.
    /// </summary>
    InitializeCompleted = 2,

    /// <summary>
    /// The client <c>initialized</c> notification has been received and the server is operating normally.
    /// </summary>
    Initialized = 3,

    /// <summary>
    /// The <c>shutdown</c> request has been processed and the server is awaiting the client
    /// <c>exit</c> notification.
    /// </summary>
    Shutdown = 4,

    /// <summary>
    /// The <c>exit</c> notification has been received or the server has been disposed.
    /// </summary>
    Exited = 5,
}