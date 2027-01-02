namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Represents the outcome of attempting to cancel a request by its identifier.
/// </summary>
public enum CancelRequestResult : byte
{
    /// <summary>
    /// Cancellation was successfully signalled to the in-flight request.
    /// </summary>
    Cancelled = 0,

    /// <summary>
    /// No matching request was found (the request does not exist or has not been registered).
    /// </summary>
    NotFound = 1,

    /// <summary>
    /// The target request had already completed before cancellation was requested.
    /// </summary>
    AlreadyCompleted = 2,

    /// <summary>
    /// The target request had already been cancelled previously.
    /// </summary>
    AlreadyCancelled = 3,
}