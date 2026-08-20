using System.Text.Json;

namespace Shimakaze.LanguageServerProtocol.Model.Generator;

/// <summary>
/// The command line entry point of the LSP meta model to C# code generator.
/// </summary>
/// <remarks>
/// <para>Usage: <c>Shimakaze.LanguageServerProtocol.Model.Generator &lt;metaModel.json&gt; [--output &lt;dir&gt;] [--namespace &lt;ns&gt;]</c></para>
/// <para>
/// The meta model JSON can be downloaded from
/// <c>https://microsoft.github.io/language-server-protocol/specifications/lsp/3.18/metaModel/metaModel.json</c>.
/// </para>
/// </remarks>
public static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Runs the generator without any interactive prompts.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>Zero on success, non-zero on failure.</returns>
    public static int Main(string[] args)
    {
        try
        {
            var options = ParseArguments(args);
            if (options is null)
            {
                PrintUsage();
                return 1;
            }
            if (options.ShowHelp)
            {
                PrintUsage();
                return 0;
            }

            string input = options.Input!;
            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"error: input file not found: {input}");
                return 1;
            }

            MetaModel? meta;
            using (var stream = File.OpenRead(input))
            {
                meta = JsonSerializer.Deserialize<MetaModel>(stream, JsonOptions);
            }
            if (meta is null)
            {
                Console.Error.WriteLine($"error: failed to parse meta model: {input}");
                return 1;
            }

            var generator = new ModelGenerator(meta, options.Namespace);
            var files = generator.Generate();
            string outputDirectory = options.Output;
            Directory.CreateDirectory(outputDirectory);
            foreach (var (name, content) in files)
            {
                File.WriteAllText(Path.Combine(outputDirectory, name), content);
            }

            Console.WriteLine($"Generated {files.Count} files into '{outputDirectory}':");
            Console.WriteLine($"  structures: {meta.Structures.Count}");
            Console.WriteLine($"  enumerations: {meta.Enumerations.Count}");
            Console.WriteLine($"  type aliases: {meta.TypeAliases.Count}");
            Console.WriteLine($"  requests: {meta.Requests.Count}");
            Console.WriteLine($"  notifications: {meta.Notifications.Count}");
            Console.WriteLine($"  unions: {generator.UnionCount}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private sealed class Options
    {
        public string? Input;
        public string Output = ".";
        public string Namespace = "Shimakaze.LanguageServerProtocol.Model";
        public bool ShowHelp;
    }

    private static Options? ParseArguments(string[] args)
    {
        var options = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h" or "--help":
                    options.ShowHelp = true;
                    break;
                case "-o" or "--output":
                    options.Output = Next(args, ref i, arg);
                    break;
                case "-n" or "--namespace":
                    options.Namespace = Next(args, ref i, arg);
                    break;
                default:
                    if (arg.StartsWith('-'))
                    {
                        Console.Error.WriteLine($"error: unknown option: {arg}");
                        return null;
                    }
                    if (options.Input is not null)
                    {
                        Console.Error.WriteLine($"error: unexpected argument: {arg}");
                        return null;
                    }
                    options.Input = arg;
                    break;
            }
        }
        if (!options.ShowHelp && options.Input is null)
        {
            Console.Error.WriteLine("error: missing input file argument.");
            return null;
        }
        return options;

        static string Next(string[] args, ref int i, string option)
        {
            if (i + 1 >= args.Length)
            {
                throw new ArgumentException($"option '{option}' requires a value.");
            }
            return args[++i];
        }
    }

    private static void PrintUsage() => Console.WriteLine("""
                Shimakaze.LanguageServerProtocol.Model.Generator
                Generates C# model code from the LSP meta model.

                Usage:
                Shimakaze.LanguageServerProtocol.Model.Generator <metaModel.json> [options]

                Options:
                -o, --output <dir>      The directory to write the generated files to (default: current directory).
                -n, --namespace <ns>    The namespace of the generated code (default: Shimakaze.LanguageServerProtocol.Model).
                -h, --help              Show this help.

                The meta model JSON can be downloaded from:
                https://microsoft.github.io/language-server-protocol/specifications/lsp/3.18/metaModel/metaModel.json
                """);
}
