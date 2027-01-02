using System.Text.Json;

using DotMake.CommandLine;

namespace Shimakaze.LanguageServerProtocol.Model.Generator;

/// <summary>
/// Generates C# model code from an LSP meta model.
/// </summary>
[CliCommand(Name = "Shimakaze.LanguageServerProtocol.Model.Generator", Description = "Generates C# model code from the LSP meta model.")]
public sealed class ModelGeneratorCommand
{
    /// <summary>
    /// Gets or sets the path to the LSP meta model JSON file.
    /// </summary>
    [CliArgument(Description = "The meta model JSON file to read.")]
    public required string Input { get; set; }

    /// <summary>
    /// Gets or sets the directory that receives the generated files.
    /// </summary>
    [CliOption(Name = "output", Alias = "o", Description = "The directory to write the generated files to.")]
    public string Output { get; set; } = ".";

    /// <summary>
    /// Gets or sets the namespace of the generated code.
    /// </summary>
    [CliOption(Name = "namespace", Alias = "n", Description = "The namespace of the generated code.")]
    public string Namespace { get; set; } = "Shimakaze.LanguageServerProtocol.Model";

    /// <summary>
    /// Runs the generation.
    /// </summary>
    /// <param name="context">The command invocation context.</param>
    /// <returns>Zero on success, non-zero on failure.</returns>
    public int Run(CliContext context)
    {
        try
        {
            if (!File.Exists(Input))
            {
                context.Error.WriteLine($"error: input file not found: {Input}");
                return 1;
            }

            MetaModel? meta;
            using (Stream stream = File.OpenRead(Input))
            {
                meta = JsonSerializer.Deserialize(stream, MetaModelJsonContext.Default.MetaModel);
            }
            if (meta is null)
            {
                context.Error.WriteLine($"error: failed to parse meta model: {Input}");
                return 1;
            }

            var emitter = new Emitter(meta, Namespace);
            int fileCount = emitter.Generate(Output);

            context.Output.WriteLine(FormattableString.Invariant($"Generated {fileCount} files into '{Output}':"));
            context.Output.WriteLine(FormattableString.Invariant($"  structures: {meta.Structures.Count}"));
            context.Output.WriteLine(FormattableString.Invariant($"  enumerations: {meta.Enumerations.Count}"));
            context.Output.WriteLine(FormattableString.Invariant($"  type aliases: {meta.TypeAliases.Count}"));
            context.Output.WriteLine(FormattableString.Invariant($"  requests: {meta.Requests.Count}"));
            context.Output.WriteLine(FormattableString.Invariant($"  notifications: {meta.Notifications.Count}"));
            context.Output.WriteLine(FormattableString.Invariant($"  unions: {emitter.UnionCount}"));
            return 0;
        }
        catch (Exception ex)
        {
            context.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }
}