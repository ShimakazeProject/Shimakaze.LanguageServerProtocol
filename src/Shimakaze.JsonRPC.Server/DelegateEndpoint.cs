
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server;

internal static class DelegateEndpoint
{
    internal const DynamicallyAccessedMemberTypes DynamicallyAccessedMemberType = DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties;

    public static JsonRpcHandler Create<[DynamicallyAccessedMembers(DynamicallyAccessedMemberType)] TDelegateReturn>(
        Delegate @delegate,
        JsonSerializerOptions jsonOptions,
        IServiceProvider? serviceProvider)
        => Create(@delegate, typeof(TDelegateReturn), jsonOptions, serviceProvider);

    public static JsonRpcHandler Create(
        Delegate @delegate,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberType)]
        Type delegateReturnType,
        JsonSerializerOptions jsonOptions,
        IServiceProvider? serviceProvider)
    {
        var parameters = @delegate.Method.GetParameters();
        var parameterTypeInfos = new Dictionary<ParameterInfo, JsonTypeInfo>();
        foreach (var parameter in parameters)
        {
            if (!IsInvocationParameter(parameter.ParameterType))
                parameterTypeInfos[parameter] = jsonOptions.GetTypeInfo(parameter.ParameterType);
        }

        var resultType = GetResultType(delegateReturnType);
        var resultTypeInfo = resultType != typeof(void)
            ? jsonOptions.GetTypeInfo(resultType)
            : null;
        var asyncFunc = CreateAsyncFunc(delegateReturnType);

        object?[] BindByPosition(JsonElement[] array)
        {
            object?[] result = new object?[parameters.Length];
            foreach (var parameter in parameterTypeInfos)
            {
                int index = parameter.Key.Position;
                if (index < array.Length)
                    result[index] = array[index].Deserialize(parameter.Value);
            }
            return result;
        }

        object?[] BindByName(Dictionary<string, JsonElement> map, JsonElement rawElement)
        {
            object?[] result = new object?[parameters.Length];
            foreach (var parameter in parameterTypeInfos)
            {
                string? name = parameter.Key.Name;
                if (string.IsNullOrEmpty(name))
                    continue;

                if (map.TryGetValue(name, out var element))
                {
                    result[parameter.Key.Position] = element.Deserialize(parameter.Value);
                }
                else if (parameterTypeInfos.Count == 1)
                {
                    // A single bindable parameter receives the entire params object, which is the
                    // convention of language server handlers such as (CompletionParams @params, CancellationToken).
                    result[parameter.Key.Position] = rawElement.Deserialize(parameter.Value);
                }
            }
            return result;
        }

        return async context =>
        {
            var paramsSource = ParamsSource.Create(context.Request.Params);
            object?[] arguments = paramsSource switch
            {
                { ByPosition: { } array } => BindByPosition(array),
                { ByName: { } map } => BindByName(map, paramsSource.RawElement),
                _ => new object?[parameters.Length]
            };

            for (int i = 0; i < arguments.Length; i++)
            {
                var parameter = parameters[i];
                arguments[i] = parameter.ParameterType switch
                {
                    var type when type == typeof(CancellationToken) => context.CancellationToken,
                    var type when type == typeof(JsonRpcContext) => context,
                    var type when type == typeof(JsonRpcRequest) => context.Request,
                    var type when type == typeof(IServiceProvider) => serviceProvider,
                    var type when type == typeof(JsonElement) => paramsSource.RawElement,
                    _ => arguments[i] ?? serviceProvider?.GetService(parameter.ParameterType) ?? (parameter.HasDefaultValue ? parameter.DefaultValue : null)
                };
            }

            object? result = @delegate.DynamicInvoke(arguments);
            if (result is not null)
                result = await asyncFunc(result).ConfigureAwait(false);

            if (!context.Request.Id.HasValue)
                return;

            context.Response = JsonRpcResponse.Success(
                context.Request.Id.Value,
                resultTypeInfo is not null
                    ? JsonSerializer.SerializeToElement(result, resultTypeInfo)
                    : default);
        };
    }

    private static Type GetResultType(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties)]
        Type funcReturnType)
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

    /// <summary>
    /// Determines whether a parameter is bound from the invocation itself instead of being
    /// deserialized from the <c>params</c> member. This includes cancellation tokens, the
    /// <see cref="JsonRpcContext"/>, the raw <see cref="JsonRpcRequest"/>, the
    /// <see cref="IServiceProvider"/> and the raw <see cref="JsonElement"/> of the <c>params</c>.
    /// </summary>
    private static bool IsInvocationParameter(Type type) => type == typeof(CancellationToken)
        || type == typeof(JsonRpcContext)
        || type == typeof(JsonRpcRequest)
        || type == typeof(IServiceProvider)
        || type == typeof(JsonElement);

    private static Func<object, Task<object?>> CreateAsyncFunc(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties)]
        Type funcReturnType)
    {
        if (funcReturnType.IsGenericType)
        {
            if (funcReturnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                return async value =>
                {
                    var task = (Task)value;
                    await task.ConfigureAwait(false);
                    return funcReturnType.GetProperty("Result")?.GetValue(task);
                };
            }
            else if (funcReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
            {
                return async value =>
                {
                    var task = (ValueTask)value;
                    await task.ConfigureAwait(false);
                    return funcReturnType.GetProperty("Result")?.GetValue(task);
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
            else if (funcReturnType.IsAssignableTo<ValueTask>())
            {
                return async value =>
                {
                    var task = (ValueTask)value;
                    await task.ConfigureAwait(false);
                    return null;
                };
            }
        }

        return async value =>
        {
            await Task.CompletedTask;
            return value;
        };
    }
}

/// <summary>
/// The <c>params</c> member of a request in a bindable form. The default value
/// represents an omitted <c>params</c> member.
/// </summary>
file readonly ref struct ParamsSource(
    JsonElement[]? byPosition,
    Dictionary<string, JsonElement>? byName,
    JsonElement? rawElement)
{
    /// <summary>
    /// Creates the source from the params of a request.
    /// </summary>
    /// <param name="parameters">The params of the request, or <see langword="null"/> when omitted.</param>
    /// <returns>The created source.</returns>
    public static ParamsSource Create(JsonRpcParams? parameters)
    {
        if (parameters is null)
            return default;

        return parameters.Value switch
        {
            JsonElement[] array => new ParamsSource(array, null, CreateRawElement(array)),
            Dictionary<string, JsonElement> map => new ParamsSource(null, map, CreateRawElement(map)),
            _ => default
        };
    }

    private static JsonElement CreateRawElement(JsonElement[] array)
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

    private static JsonElement CreateRawElement(Dictionary<string, JsonElement> map)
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

    /// <summary>
    /// Gets the params in by-position form, or <see langword="null"/> otherwise.
    /// </summary>
    public JsonElement[]? ByPosition { get; } = byPosition;

    /// <summary>
    /// Gets the params in by-name form, or <see langword="null"/> otherwise.
    /// </summary>
    public Dictionary<string, JsonElement>? ByName { get; } = byName;

    /// <summary>
    /// Gets the raw <c>params</c> member as an element, or an undefined element when
    /// the params are omitted.
    /// </summary>
    public readonly JsonElement RawElement => rawElement ?? default;
}
