namespace Shimakaze.LanguageServerProtocol.Model;

/// <summary>
/// Specifies the direction(s) in which an LSP message can be sent.
/// </summary>
[Flags]
public enum MessageDirection
{
    /// <summary>
    /// The message is sent from the client to the server.
    /// </summary>
    ClientToServer = 1,

    /// <summary>
    /// The message is sent from the server to the client.
    /// </summary>
    ServerToClient = 2,

    /// <summary>
    /// The message can be sent in either direction.
    /// </summary>
    Both = ClientToServer | ServerToClient,
}