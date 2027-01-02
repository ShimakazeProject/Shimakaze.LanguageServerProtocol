namespace Shimakaze.LanguageServerProtocol.Model;

/// <summary>
/// Marks a delegate with the client capability that enables the associated LSP message.
/// </summary>
/// <param name="capability">The client capability path, for example <c>textDocument.hover</c>.</param>
[AttributeUsage(AttributeTargets.Delegate, Inherited = false, AllowMultiple = true)]
public sealed class ClientCapabilityAttribute(string capability) : Attribute
{
    /// <summary>
    /// Gets the client capability path.
    /// </summary>
    public string Capability { get; } = capability;
}