namespace Shimakaze.LanguageServerProtocol.Model;

/// <summary>
/// Marks a type or member as being introduced in a specific LSP specification version.
/// </summary>
/// <param name="version">The LSP specification version when the type or member was introduced.</param>
[AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
public sealed class SinceAttribute(string version) : Attribute
{
    /// <summary>
    /// Gets the LSP specification version when this type or member was introduced.
    /// </summary>
    public string Version { get; } = version;
}