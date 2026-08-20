using System.Collections.Concurrent;
using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// A handler of a JSON-RPC method. The handler reads the request from
/// <see cref="JsonRpcContext.Request"/> and sets <see cref="JsonRpcContext.Response"/>
/// to reply; the returned task completes when the handling is done.
/// </summary>
/// <param name="context">The context of the method invocation.</param>
public delegate Task JsonRpcHandler(JsonRpcContext context);

/// <summary>
/// Dispatches JSON-RPC 2.0 messages to registered method handlers. This type performs no IO
/// of its own: the caller passes a JSON string or <see cref="JsonElement"/> to
/// <see cref="DispatchAsync(string, CancellationToken)"/> / <see cref="DispatchAsync(JsonElement, CancellationToken)"/>
/// and receives the JSON to send back, or <see langword="null"/> when nothing must be replied
/// (notifications and batches without responses).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="JsonRpcServer"/> class.
/// </remarks>
/// <param name="options"></param>
/// <param name="services">The provider used to resolve services for method parameters, or <see langword="null"/> for none.</param>
public sealed class JsonRpcServer(JsonSerializerOptions options, IServiceProvider? services = null) : IJsonRpcServerEndpointRouter
{
    private readonly ConcurrentDictionary<string, JsonRpcHandler> _methods = new(StringComparer.Ordinal);

    private static readonly JsonElement JsonNull = JsonElement.Parse("null");

    /// <summary>
    /// Gets the provider used to resolve services for method parameters, or
    /// <see langword="null"/> when no provider is configured.
    /// </summary>
    public IServiceProvider? Services { get; } = services;
    public JsonSerializerOptions JsonOptions { get; } = options;

    /// <summary>
    /// Gets or sets a function that resolves the cancellation token of an individual request
    /// before it is dispatched, for example to support cancelling requests by id. The function
    /// receives the parsed request and the token passed to
    /// <see cref="DispatchAsync(string, CancellationToken)"/>, and returns the token to expose
    /// on the <see cref="JsonRpcContext"/> of the request. When unset, the token passed to
    /// <see cref="DispatchAsync(string, CancellationToken)"/> is used for every request.
    /// </summary>
    public Func<JsonRpcRequest, CancellationToken, CancellationToken>? RequestCancellationTokenResolver { get; set; }

    /// <summary>
    /// Registers, or replaces, the handler of a method.
    /// </summary>
    /// <param name="method">The name of the method to handle.</param>
    /// <param name="handler">The handler to invoke.</param>
    public void Register(string method, JsonRpcHandler handler) => _methods[method] = handler;

    public JsonRpcServer Add(string method, JsonRpcHandler handler)
    {
        Register(method, handler);
        return this;
    }

    IJsonRpcServerEndpointRouter IJsonRpcServerEndpointRouter.Add(string method, JsonRpcHandler handler) => Add(method, handler);

    /// <summary>
    /// Removes the handler of a method.
    /// </summary>
    /// <param name="method">The name of the method to remove.</param>
    /// <returns><see langword="true"/> when a handler was removed.</returns>
    public bool Unregister(string method) => _methods.TryRemove(method, out _);

    /// <summary>
    /// Parses a JSON-RPC message and dispatches it.
    /// </summary>
    /// <param name="json">The JSON text of the message.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The JSON to reply with, or <see langword="null"/> when no reply is required.</returns>
    public async ValueTask<JsonElement?> DispatchAsync(string json, CancellationToken cancellationToken = default)
    {
        JsonElement message;
        try
        {
            message = JsonElement.Parse(json);
        }
        catch (JsonException exception)
        {
            var error = JsonRpcError.FromCode(JsonRpcErrorCode.ParseError, data: JsonSerializer.SerializeToElement(exception.Message, JsonRpcJsonSerializerContext.Default.String));
            return SerializeResponse(JsonRpcResponse.Failure(JsonRpcId.Null, error));
        }

        return await DispatchAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Dispatches a JSON-RPC message. Requests are answered with a response, notifications are
    /// only executed, and batches are answered according to the batching rules of the protocol.
    /// </summary>
    /// <param name="message">The parsed message.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The JSON to reply with, or <see langword="null"/> when no reply is required.</returns>
    public async ValueTask<JsonElement?> DispatchAsync(JsonElement message, CancellationToken cancellationToken = default) => message.ValueKind switch
    {
        JsonValueKind.Object => await DispatchSingleAsync(message, cancellationToken).ConfigureAwait(false),
        JsonValueKind.Array when message.GetArrayLength() == 0 => ErrorResponse(JsonRpcErrorCode.InvalidRequest),
        JsonValueKind.Array => await DispatchBatchAsync(message, cancellationToken).ConfigureAwait(false),
        _ => ErrorResponse(JsonRpcErrorCode.InvalidRequest)
    };

    /// <summary>
    /// Dispatches a single request or notification and serializes the response.
    /// </summary>
    private async ValueTask<JsonElement?> DispatchSingleAsync(JsonElement message, CancellationToken cancellationToken)
    {
        var response = await HandleSingleAsync(message, cancellationToken).ConfigureAwait(false);
        return response is null ? null : SerializeResponse(response);
    }

    /// <summary>
    /// Handles a single request or notification, or an invalid item.
    /// </summary>
    private async ValueTask<JsonRpcResponse?> HandleSingleAsync(JsonElement message, CancellationToken cancellationToken)
    {
        if (message.ValueKind != JsonValueKind.Object)
            return Failure(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);

        if (message.TryGetProperty("jsonrpc", out var version) &&
            (version.ValueKind != JsonValueKind.String || version.GetString() != JsonRpcProtocol.Version))
        {
            return Failure(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);
        }

        if (!message.TryGetProperty("method", out var methodElement) ||
            methodElement.ValueKind != JsonValueKind.String)
        {
            return Failure(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);
        }

        string method = methodElement.GetString()!;

        bool hasId = message.TryGetProperty("id", out var idElement);
        JsonRpcId? id = null;
        if (hasId)
        {
            try
            {
                id = idElement.Deserialize(JsonOptions.GetTypeInfo<JsonRpcId>());
            }
            catch (JsonException)
            {
                return Failure(JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);
            }
        }

        JsonRpcParams parameters = default;
        if (message.TryGetProperty("params", out var parametersElement) && parametersElement.ValueKind != JsonValueKind.Null)
        {
            switch (parametersElement.ValueKind)
            {
                case JsonValueKind.Array:
                    {
                        using var enumerator = parametersElement.EnumerateArray();
                        parameters = enumerator.ToArray();
                        break;
                    }
                case JsonValueKind.Object:
                    {
                        using var enumerator = parametersElement.EnumerateObject();
                        parameters = enumerator.ToDictionary(p => p.Name, p => p.Value);
                        break;
                    }
                default:
                    return Failure(id ?? JsonRpcId.Null, JsonRpcErrorCode.InvalidRequest);
            }
        }

        if (!_methods.TryGetValue(method, out var handler))
        {
            return id is null ? null : Failure(id.Value, JsonRpcErrorCode.MethodNotFound);
        }

        JsonRpcRequest request = new()
        {
            Method = method,
            Id = id,
            Params = parameters,
        };

        var token = RequestCancellationTokenResolver is { } resolver
            ? resolver(request, cancellationToken)
            : cancellationToken;

        JsonRpcContext context = new(request, token);

        try
        {
            await handler(context).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonRpcException exception)
        {
            JsonRpcError error = new()
            {
                Code = (JsonRpcErrorCode)exception.Code,
                Message = exception.Message,
                Data = exception.ErrorData,
            };
            return id is null ? null : Failure(id.Value, error);
        }
        catch (Exception exception)
        {
            return id is null
                ? null
                : Failure(id.Value, JsonRpcErrorCode.InternalError, exception.Message);
        }

        if (id is null)
            return null;

        var response = context.Response;
        if (response is null)
            return Failure(id.Value, JsonRpcErrorCode.InternalError);

        if (response.Error is null && response.Result is null)
            response.Result = JsonNull;

        return response;
    }

    /// <summary>
    /// Dispatches a batch of requests, collapsing the responses as required by the protocol.
    /// </summary>
    private async ValueTask<JsonElement?> DispatchBatchAsync(JsonElement message, CancellationToken cancellationToken)
    {
        List<JsonRpcResponse> responses = [];
        for (int i = 0; i < message.GetArrayLength(); i++)
        {
            var response = await HandleSingleAsync(message[i], cancellationToken).ConfigureAwait(false);
            if (response is not null)
                responses.Add(response);
        }

        return responses.Count switch
        {
            0 => null,
            1 => SerializeResponse(responses[0]),
            _ => JsonSerializer.SerializeToElement(responses, JsonOptions.GetTypeInfo<List<JsonRpcResponse>>())
        };
    }

    /// <summary>
    /// Serializes a response into a <see cref="JsonElement"/>.
    /// </summary>
    private JsonElement SerializeResponse(JsonRpcResponse response)
        => JsonSerializer.SerializeToElement(response, JsonOptions.GetTypeInfo<JsonRpcResponse>());

    /// <summary>
    /// Creates a failure response with a predefined error code and serializes it.
    /// </summary>
    private JsonElement? ErrorResponse(JsonRpcErrorCode code, string? message = null)
        => SerializeResponse(Failure(JsonRpcId.Null, code, message));

    /// <summary>
    /// Creates a failure response with a predefined error code.
    /// </summary>
    private static JsonRpcResponse Failure(JsonRpcId id, JsonRpcErrorCode code, string? message = null)
        => JsonRpcResponse.Failure(id, JsonRpcError.FromCode(code, message));

    /// <summary>
    /// Creates a failure response with the given error object.
    /// </summary>
    private static JsonRpcResponse Failure(JsonRpcId id, JsonRpcError error)
        => JsonRpcResponse.Failure(id, error);
}