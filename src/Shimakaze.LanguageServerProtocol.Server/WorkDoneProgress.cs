using System.Text.Json;

using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.General;
using Shimakaze.LanguageServerProtocol.Model.Progress;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Reports work done progress to the client for a single progress token by sending
/// <c>$/progress</c> notifications. Callers must follow the lifecycle sequence <see cref="Begin"/>,
/// zero or more <see cref="Report"/> calls, and then <see cref="End"/>. Create instances through
/// <see cref="LanguageServerExtensions.CreateWorkDoneProgressAsync(LanguageServer,
/// CancellationToken)"/> or <see
/// cref="LanguageServerExtensions.CreateWorkDoneProgress(LanguageServer, ProgressToken, CancellationToken)"/>.
/// </summary>
/// <param name="token">The token identifying the progress report.</param>
/// <param name="jsonOptions">The serialization options used to encode the progress values.</param>
/// <param name="sendAsync">The delegate that sends a <c>$/progress</c> notification.</param>
/// <param name="cancellationToken">The token that reports the cancellation of the operation.</param>
public sealed class WorkDoneProgress(
    ProgressToken token,
    JsonSerializerOptions jsonOptions,
    Func<ProgressParams, Task> sendAsync,
    CancellationToken cancellationToken)
{
    private readonly Lock _stateLock = new();
    private ProgressState _state;

    /// <summary>
    /// Gets the token identifying this progress report.
    /// </summary>
    public ProgressToken Token { get; } = token;

    /// <summary>
    /// Gets the token that reports the cancellation of the operation. When it is cancelled, valid
    /// progress calls short-circuit and return a cancelled <see cref="Task"/>.
    /// </summary>
    public CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>
    /// Signals the beginning of the operation. This method can be called only once per instance and
    /// must be called before <see cref="Report"/> and <see cref="End"/>.
    /// </summary>
    /// <param name="title">Mandatory title of the progress operation.</param>
    /// <param name="message">Optional, more detailed associated progress message.</param>
    /// <param name="percentage">Optional progress percentage to display, in the range [0, 100].</param>
    /// <param name="cancellable">Whether a cancel button should be shown to the user.</param>
    /// <returns>
    /// A task that completes when the notification has been sent, or a cancelled task if <see
    /// cref="CancellationToken"/> has already been cancelled.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the progress has already begun or already ended.
    /// </exception>
    public Task Begin(string title, string? message = null, uint? percentage = null, bool? cancellable = null)
    {
        using (_stateLock.EnterScope())
        {
            if (_state is ProgressState.Started)
                throw new InvalidOperationException("Work done progress has already begun.");

            if (_state is ProgressState.Ended)
                throw new InvalidOperationException("Work done progress has already ended.");

            _state = ProgressState.Started;
        }

        return Send(new WorkDoneProgressBegin
        {
            Title = title,
            Message = message,
            Percentage = percentage,
            Cancellable = cancellable,
        });
    }

    /// <summary>
    /// Reports intermediate progress of the operation. Valid only after <see cref="Begin"/> has
    /// been called and before <see cref="End"/> is called.
    /// </summary>
    /// <param name="message">Optional, more detailed associated progress message.</param>
    /// <param name="percentage">Optional progress percentage to display, in the range [0, 100].</param>
    /// <param name="cancellable">Whether a cancel button should be shown to the user.</param>
    /// <returns>
    /// A task that completes when the notification has been sent, or a cancelled task if <see
    /// cref="CancellationToken"/> has already been cancelled.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the progress has not begun yet or has already ended.
    /// </exception>
    public Task Report(string? message = null, uint? percentage = null, bool? cancellable = null)
    {
        using (_stateLock.EnterScope())
        {
            if (_state is ProgressState.NotStarted)
                throw new InvalidOperationException("Work done progress has not begun yet.");

            if (_state is ProgressState.Ended)
                throw new InvalidOperationException("Work done progress has already ended.");
        }

        return Send(new WorkDoneProgressReport
        {
            Message = message,
            Percentage = percentage,
            Cancellable = cancellable,
        });
    }

    /// <summary>
    /// Signals the end of the operation. Valid only once after <see cref="Begin"/> has been called.
    /// </summary>
    /// <param name="message">Optional final message indicating the outcome of the operation.</param>
    /// <returns>
    /// A task that completes when the notification has been sent, or a cancelled task if <see
    /// cref="CancellationToken"/> has already been cancelled.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the progress has not begun yet or has already ended.
    /// </exception>
    public Task End(string? message = null)
    {
        using (_stateLock.EnterScope())
        {
            if (_state is ProgressState.NotStarted)
                throw new InvalidOperationException("Work done progress has not begun yet.");

            if (_state is ProgressState.Ended)
                throw new InvalidOperationException("Work done progress has already ended.");

            _state = ProgressState.Ended;
        }

        return Send(new WorkDoneProgressEnd
        {
            Message = message,
        });
    }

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

internal enum ProgressState : byte
{
    NotStarted,
    Started,
    Ended,
}