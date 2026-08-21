using Shimakaze.LanguageServerProtocol.Model;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// The options that configure a <see cref="LanguageServer"/>.
/// </summary>
public sealed class LanguageServerOptions
{
    /// <summary>
    /// Gets or sets the name of the server, reported in the <c>serverInfo</c> of the
    /// initialize result.
    /// </summary>
    public string ServerName { get; set; } = "Shimakaze Language Server";

    /// <summary>
    /// Gets or sets the version of the server, reported in the <c>serverInfo</c> of the
    /// initialize result.
    /// </summary>
    public string? ServerVersion { get; set; }

    /// <summary>
    /// Gets or sets the capabilities the server provides, reported in the initialize result.
    /// </summary>
    public ServerCapabilities Capabilities { get; set; } = new();

    /// <summary>
    /// Gets or sets whether the server handles the <c>initialize</c>, <c>shutdown</c> and
    /// <c>exit</c> lifecycle requests itself and rejects other requests before initialization
    /// and after shutdown. Defaults to <see langword="true"/>.
    /// </summary>
    public bool HandleLifecycle { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the server supports cancelling requests through
    /// <c>$/cancelRequest</c> notifications. When enabled, handlers receive a cancellation
    /// token that is cancelled when the client sends a <c>$/cancelRequest</c> for the request.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool SupportCancellation { get; set; } = true;
}