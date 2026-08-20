
using System.Diagnostics.CodeAnalysis;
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
        var parameterTypeInfos = parameters.ToDictionary(i => i, p => jsonOptions.GetTypeInfo(p.ParameterType));
        var resultType = GetResultType(delegateReturnType);
        var resultTypeInfo = jsonOptions.GetTypeInfo(resultType);
        var asyncFunc = CreateAsyncFunc(delegateReturnType);

        return async context =>
        {
            Func<object?[]> func = ParamsSource.Create(
                context.Request.Params,
                jsonOptions.GetTypeInfo<JsonElement[]>(),
                jsonOptions.GetTypeInfo<Dictionary<string, JsonElement>>()) switch
            {
                { ByPosition: { } array } => object?[] () =>
                {
                    object?[] arguments = new object?[parameterTypeInfos.Count];
                    foreach (var parameter in parameterTypeInfos)
                    {
                        var type = parameter.Key.ParameterType;
                        int index = parameter.Key.Position;
                        if (index < array.Length)
                            arguments[index] = array[index].Deserialize(parameter.Value);
                    }
                    return arguments;
                }
                ,
                { ByName: { } map } => object?[] () =>
                {
                    object?[] arguments = new object?[parameterTypeInfos.Count];
                    foreach (var parameter in parameterTypeInfos)
                    {
                        var type = parameter.Key.ParameterType;
                        int index = parameter.Key.Position;

                        string? name = parameter.Key.Name;
                        if (string.IsNullOrEmpty(name))
                            continue;

                        if (map.TryGetValue(name, out var element))
                            arguments[index] = element.Deserialize(parameter.Value);
                    }
                    return arguments;
                }
                ,
                _ => object?[] () => [],
            };
            object?[] arguments = func();

            for (int i = 0; i < arguments.Length; i++)
            {
                var parameter = parameters[i];
                arguments[i] ??= serviceProvider?.GetService(parameter.ParameterType);
                arguments[i] ??= parameter.HasDefaultValue ? parameter.DefaultValue : null;
            }

            object? result = func.DynamicInvoke(arguments);
            if (result is not null)
                result = await asyncFunc(result).ConfigureAwait(false);

            if (!context.Request.Id.HasValue)
                return;

            context.Response = JsonRpcResponse.Success(
                context.Request.Id.Value,
                JsonSerializer.SerializeToElement(result, resultTypeInfo));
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
            if (funcReturnType.IsAssignableTo(typeof(Task)))
                return typeof(void);
            if (funcReturnType.IsAssignableTo(typeof(ValueTask)))
                return typeof(void);
        }

        return funcReturnType;
    }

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
            if (funcReturnType.IsAssignableTo(typeof(Task)))
            {
                return async value =>
                {
                    var task = (Task)value;
                    await task.ConfigureAwait(false);
                    return null;
                };
            }
            else if (funcReturnType.IsAssignableTo(typeof(ValueTask)))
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
    JsonTypeInfo<JsonElement[]> jsonElementArrayInfo,
    JsonTypeInfo<Dictionary<string, JsonElement>> jsonStringMapInfo)
{
    /// <summary>
    /// Creates the source from the params of a request.
    /// </summary>
    /// <param name="parameters">The params of the request, or <see langword="null"/> when omitted.</param>
    /// <param name="jsonElementArrayInfo"></param>
    /// <param name="jsonStringMapInfo"></param>
    /// <returns>The created source.</returns>
    public static ParamsSource Create(
        JsonRpcParams? parameters,
        JsonTypeInfo<JsonElement[]> jsonElementArrayInfo,
        JsonTypeInfo<Dictionary<string, JsonElement>> jsonStringMapInfo)
    {
        if (parameters is null)
            return default;

        return parameters.Value switch
        {
            JsonElement[] array => new ParamsSource(array, null, jsonElementArrayInfo, jsonStringMapInfo),
            Dictionary<string, JsonElement> map => new ParamsSource(null, map, jsonElementArrayInfo, jsonStringMapInfo),
            _ => default
        };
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
    public readonly JsonElement RawElement
    {
        get
        {
            if (ByPosition is { } array)
                return JsonSerializer.SerializeToElement(array, jsonElementArrayInfo);
            if (ByName is { } map)
                return JsonSerializer.SerializeToElement(map, jsonStringMapInfo);
            return default;
        }
    }
}
