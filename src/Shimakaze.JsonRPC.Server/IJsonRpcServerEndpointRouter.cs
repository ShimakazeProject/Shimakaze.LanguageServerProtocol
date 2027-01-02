using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

/// <summary>
/// A router of JSON-RPC methods: the target of method registration and the provider of the services
/// and serialization options used to create method handlers.
/// </summary>
public interface IJsonRpcServerEndpointRouter
{
    /// <summary>
    /// Gets the JSON serializer options used by the router to resolve <see cref="JsonTypeInfo"/>
    /// instances for handler parameters and results.
    /// </summary>
    JsonSerializerOptions JsonOptions { get; }

    /// <summary>
    /// Attempts to add a handler for the specified method.
    /// </summary>
    /// <param name="method">The name of the method to handle.</param>
    /// <param name="handler">The handler to invoke.</param>
    /// <returns><see langword="true"/> if the handler was added; otherwise, <see langword="false"/>.</returns>
    bool TryAdd(string method, JsonRpcHandler handler);

    /// <summary>
    /// Adds or updates a handler for the specified method.
    /// </summary>
    /// <param name="method">The name of the method to handle.</param>
    /// <param name="handler">The handler to invoke.</param>
    void AddOrUpdate(string method, JsonRpcHandler handler);

    /// <summary>
    /// Attempts to remove the handler for the specified method.
    /// </summary>
    /// <param name="method">The name of the method to remove.</param>
    /// <returns><see langword="true"/> if the handler was removed; otherwise, <see langword="false"/>.</returns>
    bool Remove(string method);
}

/// <summary>
/// Extension methods for <see cref="IJsonRpcServerEndpointRouter"/> that allow registering method
/// handlers from delegates.
/// </summary>
public static class IJsonRpcServerEndpointRouterExtensions
{
    private const DynamicallyAccessedMemberTypes PublicMembers = DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties;

    extension(IJsonRpcServerEndpointRouter server)
    {
        /// <summary>
        /// Adds a group of JSON-RPC methods with a common prefix.
        /// </summary>
        /// <param name="prefix">The common prefix for the group of methods.</param>
        /// <returns>The server, to allow chaining.</returns>
        public IJsonRpcServerEndpointRouter AddGroup(string prefix)
            => new JsonRpcServerEndpointGroup(server, prefix);

        /// <summary>
        /// Attempts to add a handler for the specified delegate-based method.
        /// </summary>
        /// <typeparam name="THandler">The type of the delegate representing the method handler.</typeparam>
        /// <typeparam name="TResult">The return type of the method handler.</typeparam>
        /// <param name="handler">The delegate to handle the method.</param>
        /// <returns><see langword="true"/> if the handler was added; otherwise, <see langword="false"/>.</returns>
        public bool TryAdd<THandler, [DynamicallyAccessedMembers(PublicMembers)] TResult>(THandler handler)
            where THandler : Delegate
        {
            if (typeof(TResult).IsAssignableFrom(handler.Method.ReturnType))
                throw new InvalidOperationException("Handler return type cannot be assignable to the handler delegate type.");

            if (!TryGetMethodName<THandler>(out string? method))
                return false;

            return server.TryAdd(method, CreateHandler<THandler, TResult>(handler, server.JsonOptions, server as IServiceProvider));
        }
    }

    private static bool TryGetMethodName<THandler>([NotNullWhen(true)] out string? method)
        where THandler : Delegate
    {
        method = typeof(THandler).GetCustomAttribute<JsonRpcMethodAttribute>()?.Method;
        return !string.IsNullOrEmpty(method);
    }

    private static JsonRpcHandler CreateHandler<THandler, [DynamicallyAccessedMembers(PublicMembers)] TResult>(THandler handler, JsonSerializerOptions options, IServiceProvider? serviceProvider)
        where THandler : Delegate
    {
        MethodInfo method = handler.Method;

        ParameterInfo[] parameters = method.GetParameters();
        DelegateParameterContext[] parameterContexts = GC.AllocateUninitializedArray<DelegateParameterContext>(parameters.Length);
        int bindableParameterCount = 0;
        for (int i = 0; i < parameters.Length; i++)
        {
            ParameterInfo parameter = parameters[i];
            Type parameterType = parameter.ParameterType;
            JsonTypeInfo? typeInfo = null;
            if (!IsInvocationParameter(parameterType))
            {
                typeInfo = options.GetTypeInfo(parameterType);
                bindableParameterCount++;
            }

            parameterContexts[i] = new(
                parameterType,
                parameter.Name,
                parameter.HasDefaultValue,
                parameter.DefaultValue,
                typeInfo,
                parameter.GetCustomAttribute<JsonRpcParamsAttribute>() is not null);
        }

        Type resultType = GetResultType(typeof(TResult));
        JsonTypeInfo? resultTypeInfo = resultType != typeof(void)
            ? options.GetTypeInfo(resultType)
            : null;
        var context = new DelegateHandlerContext
        {
            Method = method,
            Target = handler.Target,
            Parameters = parameterContexts,
            BindableParameterCount = bindableParameterCount,
            ResultTypeInfo = resultTypeInfo,
            AwaitResult = CreateAsyncFunc(typeof(TResult)),
            ServiceProvider = serviceProvider,
        };
        return requestContext => DelegateHandlerContext.InvokeAsync(context, requestContext);
    }

    private static bool IsInvocationParameter(Type type) => type == typeof(CancellationToken)
        || type == typeof(JsonRpcContext)
        || type == typeof(JsonRpcRequest)
        || type == typeof(IServiceProvider)
        || type == typeof(JsonElement);

    private static Type GetResultType(Type funcReturnType)
    {
        if (funcReturnType.IsGenericType)
        {
            if (funcReturnType.GetGenericTypeDefinition() == typeof(Task<>))
                return funcReturnType.GetGenericArguments()[0];
            if (funcReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
                return funcReturnType.GetGenericArguments()[0];
        }
        else
        {
            if (funcReturnType.IsAssignableTo<Task>())
                return typeof(void);
            if (funcReturnType.IsAssignableTo<ValueTask>())
                return typeof(void);
        }
        return funcReturnType;
    }

    private static Func<object, Task<object?>> CreateAsyncFunc([DynamicallyAccessedMembers(PublicMembers)] Type funcReturnType)
    {
        if (funcReturnType.IsGenericType)
        {
            if (funcReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
            {
                MethodInfo asTask = funcReturnType.GetMethod("AsTask", Type.EmptyTypes)
                    ?? throw new InvalidOperationException($"Type '{funcReturnType}' does not have an AsTask method.");
                PropertyInfo resultProperty = funcReturnType.GetProperty("Result")
                    ?? throw new InvalidOperationException($"Type '{funcReturnType}' does not have a Result property.");
                return async value =>
                {
                    var task = (Task)asTask.Invoke(value, null)!;
                    await task.ConfigureAwait(false);
                    return resultProperty.GetValue(value);
                };
            }
            if (funcReturnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                PropertyInfo resultProperty = funcReturnType.GetProperty("Result")
                    ?? throw new InvalidOperationException($"Type '{funcReturnType}' does not have a Result property.");
                return async value =>
                {
                    var task = (Task)value;
                    await task.ConfigureAwait(false);
                    return resultProperty.GetValue(value);
                };
            }
        }
        else
        {
            if (funcReturnType.IsAssignableTo<Task>())
            {
                return async value =>
                {
                    var task = (Task)value;
                    await task.ConfigureAwait(false);
                    return null;
                };
            }
            if (funcReturnType.IsAssignableTo<ValueTask>())
            {
                return async value =>
                {
                    var task = (ValueTask)value;
                    await task.ConfigureAwait(false);
                    return null;
                };
            }
        }
        return Task.FromResult<object?>;
    }
}

file readonly record struct DelegateParameterContext(
    Type Type,
    string? Name,
    bool HasDefaultValue,
    object? DefaultValue,
    JsonTypeInfo? TypeInfo,
    bool IsWholeParams);

file sealed class DelegateHandlerContext
{
    public required MethodInfo Method { get; init; }

    public object? Target { get; init; }

    public required DelegateParameterContext[] Parameters { get; init; }

    public int BindableParameterCount { get; init; }

    public JsonTypeInfo? ResultTypeInfo { get; init; }

    public required Func<object, Task<object?>> AwaitResult { get; init; }

    public IServiceProvider? ServiceProvider { get; init; }

    public static async Task InvokeAsync(DelegateHandlerContext handler, JsonRpcContext context)
    {
        try
        {
            object?[] arguments = BindArguments(handler, context);
            object? result = InvokeHandler(handler, arguments);
            if (result is not null)
                result = await handler.AwaitResult(result).ConfigureAwait(false);

            if (!context.Request.Id.HasValue)
                return;

            context.Response = JsonRpcResponse.Success(
                context.Request.Id.Value,
                handler.ResultTypeInfo is not null
                    ? JsonSerializer.SerializeToElement(result, handler.ResultTypeInfo)
                    : default);
        }
        catch (JsonRpcException)
        {
            throw;
        }
        catch (Exception exception)
        {
            context.Response = CreateErrorResponse(context, exception);
        }
    }

    private static object?[] BindArguments(DelegateHandlerContext handler, JsonRpcContext context)
    {
        JsonElement[]? byPosition = null;
        Dictionary<string, JsonElement>? byName = null;
        JsonElement rawElement = default;
        switch (context.Request.Params?.Value)
        {
            case JsonElement[] array:
                byPosition = array;
                rawElement = CreateRawArrayElement(array);
                break;

            case Dictionary<string, JsonElement> map:
                byName = map;
                rawElement = CreateRawObjectElement(map);
                break;
        }

        object?[] arguments = new object?[handler.Parameters.Length];
        if (byPosition is not null)
            BindByPosition(handler, byPosition, arguments);
        else if (byName is not null)
            BindByName(handler, byName, rawElement, arguments);
        BindInvocationParameters(handler, context, rawElement, arguments);
        return arguments;
    }

    private static void BindByPosition(DelegateHandlerContext handler, JsonElement[] byPosition, object?[] arguments)
    {
        for (int i = 0; i < handler.Parameters.Length; i++)
        {
            if (handler.Parameters[i].TypeInfo is { } typeInfo && i < byPosition.Length)
                arguments[i] = byPosition[i].Deserialize(typeInfo);
        }
    }

    private static void BindByName(DelegateHandlerContext handler, Dictionary<string, JsonElement> byName, JsonElement rawElement, object?[] arguments)
    {
        for (int i = 0; i < handler.Parameters.Length; i++)
        {
            var parameter = handler.Parameters[i];
            if (parameter.TypeInfo is not { } typeInfo)
                continue;
            if (parameter.IsWholeParams)
            {
                if (rawElement.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Null)
                    arguments[i] = rawElement.Deserialize(typeInfo);
                continue;
            }
            string? name = parameter.Name;
            if (string.IsNullOrEmpty(name))
                continue;
            if (byName.TryGetValue(name, out JsonElement element))
                arguments[i] = element.Deserialize(typeInfo);
            else if (handler.BindableParameterCount == 1)
            {
                // A single bindable parameter receives the entire params object, which is the
                // convention of language server handlers such as (CompletionParams @params, CancellationToken).
                arguments[i] = rawElement.Deserialize(typeInfo);
            }
        }
    }

    private static void BindInvocationParameters(DelegateHandlerContext handler, JsonRpcContext context, JsonElement rawElement, object?[] arguments)
    {
        for (int i = 0; i < handler.Parameters.Length; i++)
        {
            var parameter = handler.Parameters[i];
            Type parameterType = parameter.Type;
            if (parameterType == typeof(CancellationToken))
                arguments[i] = context.CancellationToken;
            else if (parameterType == typeof(JsonRpcContext))
                arguments[i] = context;
            else if (parameterType == typeof(JsonRpcRequest))
                arguments[i] = context.Request;
            else if (parameterType == typeof(IServiceProvider))
                arguments[i] = handler.ServiceProvider;
            else if (parameterType == typeof(JsonElement))
                arguments[i] = rawElement;
            else
                arguments[i] ??= handler.ServiceProvider?.GetService(parameterType) ?? (parameter.HasDefaultValue ? parameter.DefaultValue : null);
        }
    }

    private static object? InvokeHandler(DelegateHandlerContext handler, object?[] arguments)
    {
        try
        {
            return handler.Method.Invoke(handler.Target, arguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static JsonRpcResponse CreateErrorResponse(JsonRpcContext context, Exception exception)
        => JsonRpcResponse.Failure(
            context.Request.Id ?? JsonRpcId.Null,
            JsonRpcError.ServerError(
                (int)JsonRpcErrorCode.InternalError,
                exception.Message,
                JsonSerializer.SerializeToElement(
                    exception.ToString(),
                    JsonRpcJsonSerializerContext.Default.String)));

    private static JsonElement CreateRawArrayElement(JsonElement[] array)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var element in array)
                element.WriteTo(writer);
            writer.WriteEndArray();
        }
        return JsonElement.Parse(stream.ToArray());
    }

    private static JsonElement CreateRawObjectElement(Dictionary<string, JsonElement> map)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var pair in map)
            {
                writer.WritePropertyName(pair.Key);
                pair.Value.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return JsonElement.Parse(stream.ToArray());
    }
}

internal sealed class JsonRpcServerEndpointGroup(IJsonRpcServerEndpointRouter router, string prefix) : IJsonRpcServerEndpointRouter
{
    private readonly string _prefix = NormalizePrefix(prefix);

    public JsonSerializerOptions JsonOptions => router.JsonOptions;

    public bool TryAdd(string method, JsonRpcHandler handler)
        => router.TryAdd(NormalizeMethod(method), handler);

    public void AddOrUpdate(string method, JsonRpcHandler handler)
        => router.AddOrUpdate(NormalizeMethod(method), handler);

    public bool Remove(string method)
        => router.Remove(NormalizeMethod(method));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string NormalizePrefix(string prefix)
    {
        if (!prefix.EndsWith('/'))
            return $"{prefix}/";

        return prefix;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string NormalizeMethod(ReadOnlySpan<char> method)
    {
        Span<char> buffer = GC.AllocateUninitializedArray<char>(_prefix.Length + method.Length);
        _prefix.CopyTo(buffer);
        int len = _prefix.Length;

        if (method.IsEmpty)
        {
            len--;
            return buffer[..len].ToString();
        }

        if (method.StartsWith('/'))
            len--;

        method.CopyTo(buffer[len..]);
        len += method.Length;
        return buffer[..len].ToString();
    }
}