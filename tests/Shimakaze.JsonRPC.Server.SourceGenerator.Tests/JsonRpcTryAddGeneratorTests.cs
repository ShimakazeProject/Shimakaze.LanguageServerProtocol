using System.Collections.Immutable;
using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using Shimakaze.JsonRPC.Model;

namespace Shimakaze.JsonRPC.Server.SourceGenerator.Tests;

[TestClass]
public sealed class JsonRpcTryAddGeneratorTests
{
    private const string StubHintName = "JsonRpcServerEndpointRouterDelegateExtensions.g.cs";
    private const string InterceptorsHintName = "JsonRpcTryAddInterceptors.g.cs";

    private static readonly ImmutableArray<MetadataReference> BaseReferences = CreateBaseReferences();

    [TestMethod]
    public void PostInitializationEmitsInternalStubExtensionsOnly()
    {
        var result = RunGenerator("""
            namespace Sample;

            public static class Empty
            {
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        Assert.HasCount(1, result.GeneratedTrees);
        Assert.IsTrue(result.GeneratedTrees[0].FilePath.EndsWith(StubHintName, StringComparison.Ordinal));

        string stubText = GetGeneratedText(result, StubHintName);
        Assert.Contains("internal static class JsonRpcServerEndpointRouterDelegateExtensions", stubText);
        Assert.Contains("internal static bool TryAdd<THandler>(this IJsonRpcServerEndpointRouter server, string method, THandler handler)", stubText);
        Assert.Contains("internal static bool TryAdd<THandler>(this IJsonRpcServerEndpointRouter server, THandler handler)", stubText);
        Assert.DoesNotContain("public static class JsonRpcServerEndpointRouterDelegateExtensions", stubText);
    }

    [TestMethod]
    public void TwoArgTryAddMultipleBindableParametersGeneratesPositionalAndNamedBinding()
    {
        var result = RunGenerator("""
            using System;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            public static class Registration
            {
                public static void Register(IJsonRpcServerEndpointRouter router)
                {
                    router.TryAdd("math/add", (int a, int b) => a + b);
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        AssertNoCompilationErrors(result);
        Assert.HasCount(2, result.GeneratedTrees);

        string interceptorsText = GetGeneratedText(result, InterceptorsHintName);
        Assert.Contains("file sealed class InterceptsLocationAttribute(int version, string data) : global::System.Attribute", interceptorsText);
        Assert.Contains("[global::System.Runtime.CompilerServices.InterceptsLocation(", interceptorsText);
        Assert.Contains("internal static bool TryAdd_Interceptor_0(this global::Shimakaze.JsonRPC.Server.IJsonRpcServerEndpointRouter server, string method, global::System.Func<int, int, int> handler)", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.ExtractParams(context.Request.Params, jsonOptions, out var byPosition, out var byName, out var rawElement);", interceptorsText);
        Assert.Contains("if (byPosition is not null && 0 < byPosition.Length)", interceptorsText);
        Assert.Contains("arg0 = global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Deserialize<int>(byPosition[0], jsonOptions);", interceptorsText);
        Assert.Contains("else if (byName is not null && byName.TryGetValue(\"a\", out global::System.Text.Json.JsonElement arg0El))", interceptorsText);
        Assert.Contains("if (byPosition is not null && 1 < byPosition.Length)", interceptorsText);
        Assert.Contains("else if (byName is not null && byName.TryGetValue(\"b\", out global::System.Text.Json.JsonElement arg1El))", interceptorsText);
        Assert.DoesNotContain("else if (byName is not null)\r\n", interceptorsText);
        Assert.DoesNotContain("else if (byName is not null)\n", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Serialize<int>(result, jsonOptions)", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.CreateInternalError(context.Request.Id.Value, exception)", interceptorsText);
        Assert.Contains("catch (global::Shimakaze.JsonRPC.Server.JsonRpcException)", interceptorsText);
        Assert.DoesNotContain("private static void ExtractParams(", interceptorsText);
    }

    [TestMethod]
    public void TwoArgTryAddSingleBindableParameterEmitsWholeObjectFallback()
    {
        var result = RunGenerator("""
            using System;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            public sealed class Payload { public string Name { get; set; } = string.Empty; }

            public static class Registration
            {
                public static void Register(IJsonRpcServerEndpointRouter router)
                {
                    router.TryAdd("echo", (Payload payload) => payload.Name);
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        AssertNoCompilationErrors(result);

        string interceptorsText = GetGeneratedText(result, InterceptorsHintName);
        Assert.Contains("else if (byName is not null && byName.TryGetValue(\"payload\", out global::System.Text.Json.JsonElement arg0El))", interceptorsText);
        Assert.Contains("else if (byName is not null)", interceptorsText);
        Assert.Contains("arg0 = global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Deserialize<global::Sample.Payload>(rawElement, jsonOptions);", interceptorsText);
    }

    [TestMethod]
    public void TwoArgTryAddWholeParamsAndSpecialParametersGeneratesExpectedBindings()
    {
        var result = RunGenerator("""
            using System;
            using System.Text.Json;
            using System.Threading;
            using Shimakaze.JsonRPC.Model;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class DummyParamAttribute : Attribute;

            public sealed class Payload { public int Value { get; set; } }

            public delegate void AllParamsHandler(
                [JsonRpcParams] Payload whole,
                [DummyParam] int extra = 42,
                CancellationToken cancellationToken = default,
                JsonRpcContext? context = null,
                JsonRpcRequest? request = null,
                JsonElement raw = default,
                IServiceProvider? services = null);

            public static class Registration
            {
                public static void Handle(
                    [JsonRpcParams] Payload whole,
                    [DummyParam] int extra,
                    CancellationToken cancellationToken,
                    JsonRpcContext context,
                    JsonRpcRequest request,
                    JsonElement raw,
                    IServiceProvider services)
                {
                }

                public static void Register(IJsonRpcServerEndpointRouter router, AllParamsHandler namedDelegate)
                {
                    router.TryAdd("special/all", Handle);
                    router.TryAdd("special/named", namedDelegate);
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        AssertNoCompilationErrors(result);

        string interceptorsText = GetGeneratedText(result, InterceptorsHintName);
        Assert.Contains("global::Sample.Payload arg0 = rawElement.ValueKind is global::System.Text.Json.JsonValueKind.Undefined or global::System.Text.Json.JsonValueKind.Null ? default! : global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Deserialize<global::Sample.Payload>(rawElement, jsonOptions);", interceptorsText);
        Assert.Contains("int arg1 = default!;", interceptorsText);
        Assert.Contains("global::System.Threading.CancellationToken arg2 = context.CancellationToken;", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcContext arg3 = context;", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Model.JsonRpcRequest arg4 = context.Request;", interceptorsText);
        Assert.Contains("global::System.Text.Json.JsonElement arg5 = rawElement;", interceptorsText);
        Assert.Contains("global::System.IServiceProvider? arg6 = server as global::System.IServiceProvider;", interceptorsText);
        Assert.Contains("handler(arg0, arg1, arg2, arg3, arg4, arg5, arg6);", interceptorsText);
    }

    [TestMethod]
    public void OneArgTryAddAttributeOnDelegateTypeReadsMethodName()
    {
        var result = RunGenerator("""
            using Shimakaze.JsonRPC.Model;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            [JsonRpcMethod("delegate/\"quoted\"\\method")]
            public delegate string PingHandler(string message);

            public static class Registration
            {
                public static void Register(IJsonRpcServerEndpointRouter router, PingHandler handler)
                {
                    router.TryAdd(handler);
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        AssertNoCompilationErrors(result);

        string interceptorsText = GetGeneratedText(result, InterceptorsHintName);
        Assert.Contains("internal static bool TryAdd_Interceptor_0(this global::Shimakaze.JsonRPC.Server.IJsonRpcServerEndpointRouter server, global::Sample.PingHandler handler)", interceptorsText);
        Assert.Contains("return server.TryAdd(\"delegate/\\\"quoted\\\"\\\\method\", async context =>", interceptorsText);
    }

    [TestMethod]
    public void OneArgTryAddAttributeOnTargetMethodReadsMethodName()
    {
        var result = RunGenerator("""
            using System;
            using Shimakaze.JsonRPC.Model;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class DummyMethodAttribute : Attribute;

            public static class Handlers
            {
                [DummyMethod]
                [JsonRpcMethod("target/ping")]
                public static string Ping(string value) => value;
            }

            public static class Registration
            {
                public static void Register(IJsonRpcServerEndpointRouter router)
                {
                    router.TryAdd(Handlers.Ping);
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        AssertNoCompilationErrors(result);

        string interceptorsText = GetGeneratedText(result, InterceptorsHintName);
        Assert.Contains("return server.TryAdd(\"target/ping\", async context =>", interceptorsText);
        Assert.Contains("var result = handler(arg0);", interceptorsText);
    }

    [TestMethod]
    public void ReturnTypesAllSupportedKindsGenerateExpectedInvocationAndResponse()
    {
        var result = RunGenerator("""
            using System;
            using System.Threading.Tasks;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            public static class Registration
            {
                public static void Register(IJsonRpcServerEndpointRouter router)
                {
                    router.TryAdd("ret/void", () => { });
                    router.TryAdd("ret/sync", () => 123);
                    router.TryAdd("ret/genericSync", () => new System.Collections.Generic.List<int>());
                    router.TryAdd("ret/task", () => Task.CompletedTask);
                    router.TryAdd("ret/valuetask", () => default(ValueTask));
                    router.TryAdd("ret/taskOfT", () => Task.FromResult("ok"));
                    router.TryAdd("ret/valuetaskOfT", () => new ValueTask<bool>(true));
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        AssertNoCompilationErrors(result);

        string interceptorsText = GetGeneratedText(result, InterceptorsHintName);
        Assert.Contains("TryAdd_Interceptor_0", interceptorsText);
        Assert.Contains("TryAdd_Interceptor_1", interceptorsText);
        Assert.Contains("TryAdd_Interceptor_2", interceptorsText);
        Assert.Contains("TryAdd_Interceptor_3", interceptorsText);
        Assert.Contains("TryAdd_Interceptor_4", interceptorsText);
        Assert.Contains("TryAdd_Interceptor_5", interceptorsText);
        Assert.Contains("TryAdd_Interceptor_6", interceptorsText);

        Assert.Contains("handler();", interceptorsText);
        Assert.Contains("context.Response = global::Shimakaze.JsonRPC.Model.JsonRpcResponse.Success(context.Request.Id.Value, default);", interceptorsText);
        Assert.Contains("var result = handler();", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Serialize<int>(result, jsonOptions)", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Serialize<global::System.Collections.Generic.List<int>>(result, jsonOptions)", interceptorsText);
        Assert.Contains("await handler().ConfigureAwait(false);", interceptorsText);
        Assert.Contains("var result = await handler().ConfigureAwait(false);", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Serialize<string>(result, jsonOptions)", interceptorsText);
        Assert.Contains("global::Shimakaze.JsonRPC.Server.JsonRpcHandlerHelpers.Serialize<bool>(result, jsonOptions)", interceptorsText);
    }

    [TestMethod]
    public void NegativeCasesSkippedWithoutGeneratingInterceptors()
    {
        var result = RunGenerator("""
            using System;
            using System.Threading.Tasks;
            using Shimakaze.JsonRPC.Model;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            public static class OtherExtensions
            {
                public static bool TryAdd(this IJsonRpcServerEndpointRouter router, string method, int value) => false;
            }

            public sealed class FakeRouter
            {
                public bool TryAdd(string method, Action handler) => false;
                public bool TryAdd(string a, string b, string c) => false;
            }

            public delegate void UnattributedDelegate();

            [JsonRpcMethod("")]
            public delegate void EmptyMethodDelegate();

            public static class Registration
            {
                public static void LocalMethod() { }

                private static bool TryAdd(string method, Action handler) => false;

                public static void Register(IJsonRpcServerEndpointRouter router, FakeRouter fake, UnattributedDelegate unattributed, EmptyMethodDelegate emptyMethod)
                {
                    // Interface method (non-extension)
                    router.TryAdd("direct", static _ => Task.CompletedTask);

                    // Non-extension instance method
                    fake.TryAdd("instance", LocalMethod);

                    // Wrong argument count
                    fake.TryAdd("a", "b", "c");

                    // Non-member-access call
                    TryAdd("local", LocalMethod);

                    // Different extension class
                    router.TryAdd("other", 123);

                    // Different method name
                    router.Remove("removed");

                    // One-argument TryAdd with missing [JsonRpcMethod] on delegate & method
                    router.TryAdd(unattributed);
                    router.TryAdd(LocalMethod);

                    // One-argument TryAdd with empty [JsonRpcMethod("")]
                    router.TryAdd(emptyMethod);

                    // Non-concrete Delegate base type (no DelegateInvokeMethod)
                    router.TryAdd("baseDelegate", (Delegate)LocalMethod);

                    // Unbound generic type parameter (not INamedTypeSymbol)
                    RegisterGeneric(router, LocalMethod);
                }

                private static void RegisterGeneric<THandler>(IJsonRpcServerEndpointRouter router, THandler handler)
                    where THandler : Delegate
                    => router.TryAdd("generic", handler);
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        Assert.HasCount(1, result.GeneratedTrees);
        Assert.IsTrue(result.GeneratedTrees[0].FilePath.EndsWith(StubHintName, StringComparison.Ordinal));
    }

    [TestMethod]
    public void NegativeCaseUnresolvedOrInvalidInvocationSkippedGracefully()
    {
        var result = RunGenerator("""
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            public static class Registration
            {
                public static void Register(IJsonRpcServerEndpointRouter router)
                {
                    unknownReceiver.TryAdd("bad", () => { });
                    router.TryAdd("bad", 12345);
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        Assert.HasCount(1, result.GeneratedTrees);
        Assert.IsTrue(result.GeneratedTrees[0].FilePath.EndsWith(StubHintName, StringComparison.Ordinal));
    }

    [TestMethod]
    public void TwoArgTryAddDelegateVariableExpressionResolvesInvokeMethod()
    {
        var result = RunGenerator("""
            using System;
            using Shimakaze.JsonRPC.Server;

            namespace Sample;

            public delegate int CustomAdder(int left, int right);

            public static class Registration
            {
                public static void Register(IJsonRpcServerEndpointRouter router, CustomAdder adder)
                {
                    router.TryAdd("var/add", adder);
                }
            }
            """);

        Assert.IsEmpty(result.Diagnostics);
        AssertNoCompilationErrors(result);

        string interceptorsText = GetGeneratedText(result, InterceptorsHintName);
        Assert.Contains("byName.TryGetValue(\"left\"", interceptorsText);
        Assert.Contains("byName.TryGetValue(\"right\"", interceptorsText);
    }

    private static GeneratorTestResult RunGenerator(string source)
    {
        var parseOptions = CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "Shimakaze.JsonRPC.Server.Generated")]);

        var syntaxTree = CSharpSyntaxTree.ParseText(source, parseOptions, path: "TestInput.cs");
        var compilation = CSharpCompilation.Create(
            assemblyName: "GeneratorTestAssembly",
            syntaxTrees: [syntaxTree],
            references: BaseReferences,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        IIncrementalGenerator generator = new JsonRpcTryAddGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            parseOptions: parseOptions);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);
        var runResult = driver.GetRunResult();
        return new GeneratorTestResult(runResult.GeneratedTrees, diagnostics, outputCompilation);
    }

    private static string GetGeneratedText(GeneratorTestResult result, string hintName)
    {
        var tree = result.GeneratedTrees.Single(t => t.FilePath.EndsWith(hintName, StringComparison.Ordinal));
        return tree.GetText().ToString();
    }

    private static void AssertNoCompilationErrors(GeneratorTestResult result)
    {
        var errors = result.OutputCompilation
            .GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static e => e.ToString())));
    }

    private static ImmutableArray<MetadataReference> CreateBaseReferences()
    {
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        List<MetadataReference> references = [];

        void AddAssembly(System.Reflection.Assembly assembly)
        {
            if (!string.IsNullOrEmpty(assembly.Location)
                && paths.Add(assembly.Location))
                references.Add(MetadataReference.CreateFromFile(assembly.Location));
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!assembly.IsDynamic)
                AddAssembly(assembly);
        }

        AddAssembly(typeof(object).Assembly);
        AddAssembly(typeof(Enumerable).Assembly);
        AddAssembly(typeof(JsonElement).Assembly);
        AddAssembly(typeof(ValueTask).Assembly);
        AddAssembly(typeof(IServiceProvider).Assembly);
        AddAssembly(typeof(JsonRpcRequest).Assembly);
        AddAssembly(typeof(IJsonRpcServerEndpointRouter).Assembly);

        return [.. references];
    }

    private sealed record GeneratorTestResult(
        ImmutableArray<SyntaxTree> GeneratedTrees,
        ImmutableArray<Diagnostic> Diagnostics,
        Compilation OutputCompilation);
}