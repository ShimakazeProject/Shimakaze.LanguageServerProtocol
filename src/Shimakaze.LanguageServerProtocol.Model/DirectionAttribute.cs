namespace Shimakaze.LanguageServerProtocol.Model;

/// <summary>
/// Marks a delegate with the direction in which the associated LSP message can be sent.
/// </summary>
/// <param name="direction">The direction(s) in which the message can be sent.</param>
[AttributeUsage(AttributeTargets.Delegate, Inherited = false, AllowMultiple = true)]
public sealed class DirectionAttribute(MessageDirection direction) : Attribute
{
    /// <summary>
    /// Gets the direction(s) in which the associated LSP message can be sent.
    /// </summary>
    public MessageDirection Direction { get; } = direction;
}