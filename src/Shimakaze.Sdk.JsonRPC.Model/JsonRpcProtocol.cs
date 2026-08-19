namespace Shimakaze.Sdk.JsonRPC.Model;

/// <summary>
/// Constants of the JSON-RPC 2.0 protocol.
/// </summary>
public static class JsonRpcProtocol
{
    /// <summary>
    /// The version of the JSON-RPC protocol. MUST be exactly "2.0".
    /// </summary>
    public const string Version = "2.0";

    /// <summary>
    /// The lowest reserved error code. Codes from and including this value
    /// to <see cref="JsonRpcErrorCode.ServerErrorMax"/> are reserved for pre-defined errors.
    /// </summary>
    public const int ReservedErrorRangeStart = -32768;

    /// <summary>
    /// The highest reserved error code.
    /// </summary>
    public const int ReservedErrorRangeEnd = -32000;
}
