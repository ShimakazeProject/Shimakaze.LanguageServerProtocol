using System.Text.Json;

using Shimakaze.JsonRPC.Model;
using Shimakaze.JsonRPC.Server;
using Shimakaze.LanguageServerProtocol.Model;

namespace Shimakaze.LanguageServerProtocol.Server;

/// <summary>
/// Extension methods for <see cref="LanguageServer"/> that provide convenient
/// methods for sending notifications and requests to the client.
/// </summary>
public static class LanguageServerExtensions
{
    extension(LanguageServer server)
    {
        /// <summary>
        /// Sends a notification to the client.
        /// </summary>
        /// <param name="method">The name of the method to invoke on the client.</param>
        /// <param name="parameters">The parameters of the notification, or <see langword="null"/> when omitted.</param>
        public void SendNotification(string method, JsonRpcParams? parameters = null)
            => server.PostRequest(JsonRpcRequest.CreateNotification(method, parameters));

        /// <summary>
        /// Sends a notification to the client.
        /// </summary>
        /// <param name="method">The name of the method to invoke on the client.</param>
        /// <param name="parameters">The parameters of the notification.</param>
        public void SendNotification<T>(string method, T parameters)
            => server.PostRequest(JsonRpcRequest.CreateNotification(method, JsonRpcMessageHelpers.ToParams(parameters, server.JsonOptions)));

        /// <summary>
        /// Sends a request to the client and awaits the response.
        /// </summary>
        /// <typeparam name="TResult">The type of the result of the request.</typeparam>
        /// <param name="method">The name of the method to invoke on the client.</param>
        /// <param name="parameters">The parameters of the request, or <see langword="null"/> when omitted.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>The result of the request, or the default when the result is <c>null</c>.</returns>
        /// <exception cref="JsonRpcException">The client answered the request with an error.</exception>
        public Task<TResult?> SendRequestAsync<TResult>(string method, JsonRpcParams? parameters = null, CancellationToken cancellationToken = default)
            => server.SendRequestCoreAsync<TResult>(JsonRpcRequest.Create(method, server.NextRequestId(), parameters), cancellationToken);

        /// <summary>
        /// Sends a request to the client and awaits the response.
        /// </summary>
        /// <typeparam name="TResult">The type of the result of the request.</typeparam>
        /// <typeparam name="TParams">The type of the parameters of the request.</typeparam>
        /// <param name="method">The name of the method to invoke on the client.</param>
        /// <param name="parameters">The parameters of the request.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>The result of the request, or the default when the result is <c>null</c>.</returns>
        /// <exception cref="JsonRpcException">The client answered the request with an error.</exception>
        public Task<TResult?> SendRequestAsync<TResult, TParams>(string method, TParams parameters, CancellationToken cancellationToken = default)
            => server.SendRequestCoreAsync<TResult>(JsonRpcRequest.Create(method, server.NextRequestId(), JsonRpcMessageHelpers.ToParams(parameters, server.JsonOptions)), cancellationToken);

        /// <summary>
        /// Sends a <c>window/showMessage</c> notification to the client.
        /// </summary>
        /// <param name="type">The type of the message.</param>
        /// <param name="message">The actual message.</param>
        public void SendShowMessage(MessageType type, string message)
            => server.SendNotification(LspMethods.Notification.ShowMessage, new ShowMessageParams { Type = type, Message = message });

        /// <summary>
        /// Sends a <c>window/logMessage</c> notification to the client.
        /// </summary>
        /// <param name="type">The type of the message.</param>
        /// <param name="message">The actual message.</param>
        public void SendLogMessage(MessageType type, string message)
            => server.SendNotification(LspMethods.Notification.LogMessage, new LogMessageParams { Type = type, Message = message });

        /// <summary>
        /// Sends a <c>textDocument/publishDiagnostics</c> notification to the client.
        /// </summary>
        /// <param name="uri">The URI for which diagnostic information is reported.</param>
        /// <param name="diagnostics">The diagnostic information items.</param>
        /// <param name="version">Optional version number of the document.</param>
        public void SendPublishDiagnostics(string uri, IReadOnlyList<Diagnostic> diagnostics, int? version = null)
            => server.SendNotification(LspMethods.Notification.PublishDiagnostics, new PublishDiagnosticsParams
            {
                Uri = uri,
                Diagnostics = [.. diagnostics],
                Version = version,
            });

        /// <summary>
        /// Sends a <c>$/logTrace</c> notification to the client.
        /// </summary>
        /// <param name="message">The message to log.</param>
        /// <param name="verbose">Optional verbose trace information.</param>
        public void SendTraceMessage(string message, string? verbose = null)
            => server.SendNotification(LspMethods.Notification.LogTrace, new LogTraceParams { Message = message, Verbose = verbose });

        /// <summary>
        /// Creates a work done progress reporter by asking the client to create a progress token
        /// through the <c>window/workDoneProgress/create</c> request, and returns a
        /// <see cref="WorkDoneProgress"/> that reports to the token.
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
        /// <param name="token">The token to report progress to.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>The created progress reporter.</returns>
        public WorkDoneProgress CreateWorkDoneProgress(ProgressToken token, CancellationToken cancellationToken = default)
            => new(token, server.JsonOptions, server.SendProgressAsync, cancellationToken);
    }
}
