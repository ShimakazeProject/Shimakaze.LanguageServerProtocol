namespace Shimakaze.LanguageServerProtocol.Model;

/// <summary>
/// Marks a type or member as being introduced in a specific LSP specification version.
/// </summary>
[AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
public sealed class SinceAttribute(string version) : Attribute
{
    /// <summary>
    /// The LSP specification version when this type or member was introduced.
    /// </summary>
    public string Version { get; } = version;
}