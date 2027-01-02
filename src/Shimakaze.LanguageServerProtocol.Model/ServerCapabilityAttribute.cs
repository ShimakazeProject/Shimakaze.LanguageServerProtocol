namespace Shimakaze.LanguageServerProtocol.Model;

/// <summary>
/// Marks a delegate with the server capability that enables the associated LSP message.
/// </summary>
/// <param name="capability">The server capability path, for example <c>hoverProvider</c>.</param>
[AttributeUsage(AttributeTargets.Delegate, Inherited = false, AllowMultiple = true)]
public sealed class ServerCapabilityAttribute(string capability) : Attribute
{
    /// <summary>
    /// Gets the server capability path.
    /// </summary>
    public string Capability { get; } = capability;
}