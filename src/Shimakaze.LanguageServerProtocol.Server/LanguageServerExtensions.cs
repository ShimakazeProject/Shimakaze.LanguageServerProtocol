using System.Text.Json;

using Shimakaze.LanguageServerProtocol.Model;
using Shimakaze.LanguageServerProtocol.Model.Diagnostics;
using Shimakaze.LanguageServerProtocol.Model.Features;
using Shimakaze.LanguageServerProtocol.Model.Progress;
using Shimakaze.LanguageServerProtocol.Model.Window;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Extension methods for <see cref="LanguageServer"/> that provide convenient helpers for
/// sending LSP notifications, requests, and work done progress reports to the client.
/// </summary>
public static class LanguageServerExtensions
{
    extension(LanguageServer server)
    {
        /// <summary>
        /// Sends a <c>window/showMessage</c> notification to the client.
        /// </summary>
        /// <param name="type">The message type.</param>
        /// <param name="message">The message text.</param>
        public void SendShowMessage(MessageType type, string message)
            => server.SendNotification(LspMethods.Notification.ShowMessage, new ShowMessageParams { Type = type, Message = message });

        /// <summary>
        /// Asynchronously sends a <c>window/showMessage</c> notification to the client.
        /// </summary>
        /// <param name="type">The message type.</param>
        /// <param name="message">The message text.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A value task representing the asynchronous send operation.</returns>
        public ValueTask SendShowMessageAsync(MessageType type, string message, CancellationToken cancellationToken = default)
            => server.SendNotificationAsync(LspMethods.Notification.ShowMessage, new ShowMessageParams { Type = type, Message = message }, cancellationToken);

        /// <summary>
        /// Sends a <c>window/logMessage</c> notification to the client.
        /// </summary>
        /// <param name="type">The log message type.</param>
        /// <param name="message">The log message text.</param>
        public void SendLogMessage(MessageType type, string message)
            => server.SendNotification(LspMethods.Notification.LogMessage, new LogMessageParams { Type = type, Message = message });

        /// <summary>
        /// Asynchronously sends a <c>window/logMessage</c> notification to the client.
        /// </summary>
        /// <param name="type">The log message type.</param>
        /// <param name="message">The log message text.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A value task representing the asynchronous send operation.</returns>
        public ValueTask SendLogMessageAsync(MessageType type, string message, CancellationToken cancellationToken = default)
            => server.SendNotificationAsync(LspMethods.Notification.LogMessage, new LogMessageParams { Type = type, Message = message }, cancellationToken);

        /// <summary>
        /// Sends a <c>textDocument/publishDiagnostics</c> notification to the client.
        /// </summary>
        /// <param name="uri">The URI of the document for which diagnostics are reported.</param>
        /// <param name="diagnostics">The collection of diagnostic items.</param>
        /// <param name="version">An optional version number of the document.</param>
        public void SendPublishDiagnostics(string uri, IReadOnlyList<Diagnostic> diagnostics, int? version = null)
            => server.SendNotification(LspMethods.Notification.PublishDiagnostics, new PublishDiagnosticsParams
            {
                Uri = uri,
                Diagnostics = [.. diagnostics],
                Version = version,
            });

        /// <summary>
        /// Asynchronously sends a <c>textDocument/publishDiagnostics</c> notification to the client.
        /// </summary>
        /// <param name="uri">The URI of the document for which diagnostics are reported.</param>
        /// <param name="diagnostics">The collection of diagnostic items.</param>
        /// <param name="version">An optional version number of the document.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A value task representing the asynchronous send operation.</returns>
        public ValueTask SendPublishDiagnosticsAsync(string uri, IReadOnlyList<Diagnostic> diagnostics, int? version = null, CancellationToken cancellationToken = default)
            => server.SendNotificationAsync(
                LspMethods.Notification.PublishDiagnostics,
                new PublishDiagnosticsParams
                {
                    Uri = uri,
                    Diagnostics = [.. diagnostics],
                    Version = version,
                },
                cancellationToken);

        /// <summary>
        /// Sends a <c>$/logTrace</c> notification to the client.
        /// </summary>
        /// <param name="message">The trace message text.</param>
        /// <param name="verbose">Optional verbose trace details.</param>
        public void SendTraceMessage(string message, string? verbose = null)
            => server.SendNotification(LspMethods.Notification.LogTrace, new LogTraceParams { Message = message, Verbose = verbose });

        /// <summary>
        /// Asynchronously sends a <c>$/logTrace</c> notification to the client.
        /// </summary>
        /// <param name="message">The trace message text.</param>
        /// <param name="verbose">Optional verbose trace details.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A value task representing the asynchronous send operation.</returns>
        public ValueTask SendTraceMessageAsync(string message, string? verbose = null, CancellationToken cancellationToken = default)
            => server.SendNotificationAsync(LspMethods.Notification.LogTrace, new LogTraceParams { Message = message, Verbose = verbose }, cancellationToken);

        /// <summary>
        /// Creates a work done progress reporter by asking the client to create a progress token
        /// through <c>window/workDoneProgress/create</c>, and returns a <see
        /// cref="WorkDoneProgress"/> bound to that token.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>The created progress reporter.</returns>
        public async Task<WorkDoneProgress> CreateWorkDoneProgressAsync(CancellationToken cancellationToken = default)
        {
            ProgressToken token = Guid.NewGuid().ToString("N");
            await server.SendRequestAsync<JsonElement, WorkDoneProgressCreateParams>(LspMethods.Request.WorkDoneProgressCreate, new WorkDoneProgressCreateParams { Token = token }, cancellationToken).ConfigureAwait(false);
            return server.CreateWorkDoneProgress(token, cancellationToken);
        }

        /// <summary>
        /// Creates a work done progress reporter for an existing progress token.
        /// </summary>
        /// <param name="token">The token identifying the progress report.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>The created progress reporter.</returns>
        public WorkDoneProgress CreateWorkDoneProgress(ProgressToken token, CancellationToken cancellationToken = default)
            => new(token, server.JsonOptions, progress => server.SendNotificationAsync(LspMethods.Notification.Progress, progress, CancellationToken.None).AsTask(), cancellationToken);
    }
}