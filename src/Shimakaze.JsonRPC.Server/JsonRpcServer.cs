using System.Collections.Concurrent;
using System.Text.Json;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// A handler of a JSON-RPC method. The handler reads the request from <see
/// cref="JsonRpcContext.Request"/> and sets <see cref="JsonRpcContext.Response"/> to reply; the
/// returned task completes when the handling is done.
/// </summary>
/// <param name="context">The context of the method invocation.</param>
public delegate Task JsonRpcHandler(JsonRpcContext context);

/// <summary>
/// Dispatches JSON-RPC 2.0 messages to registered method handlers. This type performs no IO of its
/// own: the caller passes a JSON string or <see cref="JsonElement"/> to <see
/// cref="DispatchAsync(JsonElement, CancellationToken)"/> and receives the JSON to send back, or
/// <see langword="null"/> when nothing must be replied (notifications and batches without responses).
/// </summary>
/// <remarks>Initializes a new instance of the <see cref="JsonRpcServer"/> class.</remarks>
public class JsonRpcServer : IJsonRpcServerEndpointRouter, IJsonRpcServer
{
    private readonly ConcurrentDictionary<string, JsonRpcHandler> _methods = new(StringComparer.Ordinal);

    private static readonly JsonElement JsonNull = JsonElement.Parse("null");

    /// <summary>
    /// Gets or sets a function that resolves the cancellation token of an individual request before
    /// it is dispatched, for example to support cancelling requests by id. The function receives
    /// the parsed request and the token passed to <see cref="DispatchAsync(JsonElement,
    /// CancellationToken)"/>, and returns the token to expose on the <see cref="JsonRpcContext"/>
    /// of the request. When unset, the token passed to <see cref="DispatchAsync(JsonElement,
    /// CancellationToken)"/> is used for every request.
    /// </summary>
    public Func<JsonRpcRequest, CancellationToken, CancellationToken>? RequestCancellationTokenResolver { get; set; }

    /// <inheritdoc/>
    public virtual JsonSerializerOptions JsonOptions { get; set; } = new(JsonSerializerDefaults.Web);

    /// <inheritdoc/>
    public virtual bool TryAdd(string method, JsonRpcHandler handler) => _methods.TryAdd(method, handler);

    /// <inheritdoc/>
    public virtual void AddOrUpdate(string method, JsonRpcHandler handler)
        => _methods.AddOrUpdate(method, handler, (_, _) => handler);

    /// <inheritdoc/>
    public virtual bool Remove(string method) => _methods.TryRemove(method, out _);

    /// <inheritdoc/>
    public virtual async ValueTask<JsonElement?> DispatchAsync(JsonElement message, CancellationToken cancellationToken = default) => message.ValueKind switch
    {
        JsonValueKind.Object => await DispatchSingleAsync(message, cancellationToken).ConfigureAwait(false),
        JsonValueKind.Array when message.GetArrayLength() == 0 => IJsonRpcServer.ErrorResponse(JsonRpcErrorCode.InvalidRequest),
        JsonValueKind.Array => await DispatchBatchAsync(message, cancellationToken).ConfigureAwait(false),
        _ => IJsonRpcServer.ErrorResponse(JsonRpcErrorCode.InvalidRequest)
    };

    /// <summary>
    /// Dispatches a single request or notification and serializes the response.
    /// </summary>
    private async ValueTask<JsonElement?> DispatchSingleAsync(JsonElement message, CancellationToken cancellationToken)
    {
        var response = await HandleSingleAsync(message, cancellationToken).ConfigureAwait(false);
        return response is null ? null : IJsonRpcServer.SerializeResponse(response);
    }

    /// <summary>
    /// Handles a single request or notification, or an invalid item.
    /// </summary>
    private async ValueTask<JsonRpcResponse?> HandleSingleAsync(JsonElement message, CancellationToken cancellationToken)
    {
        if (message.ValueKind != JsonValueKind.Object)
            return JsonRpcResponse.Failure(JsonRpcId.Null, JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest));

        if (message.TryGetProperty("jsonrpc", out var version) &&
            (version.ValueKind != JsonValueKind.String || version.GetString() != JsonRpcProtocol.Version))
        {
            return JsonRpcResponse.Failure(JsonRpcId.Null, JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest));
        }

        if (!message.TryGetProperty("method", out var methodElement) ||
            methodElement.ValueKind != JsonValueKind.String)
        {
            return JsonRpcResponse.Failure(JsonRpcId.Null, JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest));
        }

        string method = methodElement.GetString()!;

        bool hasId = message.TryGetProperty("id", out var idElement);
        JsonRpcId? id = null;
        if (hasId)
        {
            try
            {
                id = idElement.Deserialize(JsonRpcJsonSerializerContext.Default.JsonRpcId);
            }
            catch (JsonException)
            {
                return JsonRpcResponse.Failure(JsonRpcId.Null, JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest));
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
                    return JsonRpcResponse.Failure(id ?? JsonRpcId.Null, JsonRpcError.FromCode(JsonRpcErrorCode.InvalidRequest));
            }
        }

        if (!_methods.TryGetValue(method, out var handler))
        {
            return id is null ? null : JsonRpcResponse.Failure(id.Value, JsonRpcError.FromCode(JsonRpcErrorCode.MethodNotFound));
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
            return id is null ? null : JsonRpcResponse.Failure(id.Value, error);
        }
        catch (Exception exception)
        {
            return id is null
                ? null
                : JsonRpcResponse.Failure(id.Value, JsonRpcError.FromCode(JsonRpcErrorCode.InternalError, exception.Message));
        }

        if (id is null)
            return null;

        var response = context.Response;
        if (response is null)
            return JsonRpcResponse.Failure(id.Value, JsonRpcError.FromCode(JsonRpcErrorCode.InternalError));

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
            1 => IJsonRpcServer.SerializeResponse(responses[0]),
            _ => JsonSerializer.SerializeToElement(responses, JsonRpcJsonSerializerContext.Default.ListJsonRpcResponse)
        };
    }
}