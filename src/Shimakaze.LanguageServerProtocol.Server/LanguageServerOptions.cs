using System.Text.Json;

using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.General;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Options that configure a <see cref="LanguageServer"/>.
/// </summary>
public sealed class LanguageServerOptions
{
    /// <summary>
    /// Gets or sets the JSON options used by the server.
    /// </summary>
    public JsonSerializerOptions JsonOptions { get; set; } = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Gets or sets the name of the server, reported in the <c>serverInfo</c> member of the
    /// <c>initialize</c> result.
    /// </summary>
    public string ServerName { get; set; } = "Shimakaze Language Server";

    /// <summary>
    /// Gets or sets the version of the server, reported in the <c>serverInfo</c> member of the
    /// <c>initialize</c> result.
    /// </summary>
    public string? ServerVersion { get; set; }

    /// <summary>
    /// Gets or sets the capabilities provided by the server, reported in the <c>initialize</c> result.
    /// </summary>
    public ServerCapabilities Capabilities { get; set; } = new();

    /// <summary>
    /// Gets or sets whether the server handles the <c>initialize</c>, <c>initialized</c>,
    /// <c>shutdown</c>, and <c>exit</c> lifecycle messages itself and validates incoming requests
    /// and notifications before initialization, while awaiting <c>initialized</c>, after shutdown,
    /// and after exit according to the LSP specification. Defaults to <see langword="true"/>.
    /// </summary>
    public bool HandleLifecycle { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the server supports cancelling in-flight requests through
    /// <c>$/cancelRequest</c> notifications. When enabled, handlers receive a <see
    /// cref="CancellationToken"/> that is cancelled when the client sends <c>$/cancelRequest</c>
    /// for that request. Defaults to <see langword="true"/>.
    /// </summary>
    public bool SupportCancellation { get; set; } = true;

    /// <summary>
    /// Gets or sets the asynchronous delegate used to send outgoing JSON-RPC messages to the client.
    /// </summary>
    public Func<string, CancellationToken, ValueTask>? MessageSender { get; set; }
}