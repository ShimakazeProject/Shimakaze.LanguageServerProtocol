using System.Text.Json.Serialization;

namespace Shimakaze.LanguageServerProtocol.Model.Generator;

/// <summary>
/// Source-generated JSON serialization context for the meta model types.
/// </summary>
[JsonSerializable(typeof(MetaModel))]
[JsonSerializable(typeof(TypeRef))]
internal sealed partial class MetaModelJsonContext : JsonSerializerContext;
