using System.Text.Json;

using Shimakaze.LanguageServerProtocol.Model;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Reports work done progress to the client for a single progress token by sending
/// <c>$/progress</c> notifications. Create instances through
/// <see cref="LanguageServerExtensions.CreateWorkDoneProgressAsync(LanguageServer, CancellationToken)"/> or
/// <see cref="LanguageServerExtensions.CreateWorkDoneProgress(LanguageServer, ProgressToken, CancellationToken)"/>.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="WorkDoneProgress"/> class.
/// </remarks>
/// <param name="token">The token identifying the progress report.</param>
/// <param name="jsonOptions">The serialization options used to encode the progress values.</param>
/// <param name="sendAsync">The function that sends a <c>$/progress</c> notification.</param>
/// <param name="cancellationToken">The token that reports the cancellation of the operation.</param>
public sealed class WorkDoneProgress(
    ProgressToken token,
    JsonSerializerOptions jsonOptions,
    Func<ProgressParams, Task> sendAsync,
    CancellationToken cancellationToken)
{
    /// <summary>
    /// Gets the token identifying this progress report.
    /// </summary>
    public ProgressToken Token { get; } = token;

    /// <summary>
    /// Gets the token that reports the cancellation of the operation. When it is cancelled,
    /// further reports are no-ops that return a cancelled task.
    /// </summary>
    public CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>
    /// Signals the beginning of the operation.
    /// </summary>
    /// <param name="title">Mandatory title of the progress operation.</param>
    /// <param name="message">Optional, more detailed associated progress message.</param>
    /// <param name="percentage">Optional progress percentage to display, in the range [0, 100].</param>
    /// <param name="cancellable">Whether a cancel button should be shown to the user.</param>
    /// <returns>A task that completes when the notification has been sent.</returns>
    public Task Begin(string title, string? message = null, uint? percentage = null, bool? cancellable = null)
        => Send(new WorkDoneProgressBegin
        {
            Title = title,
            Message = message,
            Percentage = percentage,
            Cancellable = cancellable,
        });

    /// <summary>
    /// Reports progress of the operation.
    /// </summary>
    /// <param name="message">Optional, more detailed associated progress message.</param>
    /// <param name="percentage">Optional progress percentage to display, in the range [0, 100].</param>
    /// <param name="cancellable">Whether a cancel button should be shown to the user.</param>
    /// <returns>A task that completes when the notification has been sent.</returns>
    public Task Report(string? message = null, uint? percentage = null, bool? cancellable = null)
        => Send(new WorkDoneProgressReport
        {
            Message = message,
            Percentage = percentage,
            Cancellable = cancellable,
        });

    /// <summary>
    /// Signals the end of the operation.
    /// </summary>
    /// <param name="message">Optional, a final message indicating the outcome of the operation.</param>
    /// <returns>A task that completes when the notification has been sent.</returns>
    public Task End(string? message = null)
        => Send(new WorkDoneProgressEnd
        {
            Message = message,
        });

    private Task Send<T>(T progress)
    {
        if (CancellationToken.IsCancellationRequested)
            return Task.FromCanceled(CancellationToken);

        return sendAsync(new ProgressParams
        {
            Token = Token,
            Value = JsonRpcMessageHelpers.ToLSPAny(progress, jsonOptions),
        });
    }
}