namespace Shimakaze.LanguageServerProtocol.Model.Generator;

/// <summary>
/// Turns an LSP meta model into C# source files.
/// </summary>
public sealed partial class Emitter
{
    private readonly MetaModel _meta;
    private readonly string _namespace;
    private readonly HashSet<string> _typeNames = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, StructureDef> _structures = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, EnumDef> _enumerations = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, TypeAliasDef> _aliases = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, StructureInfo> _flattened = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, UnionInfo> _unions = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, MessageDef> _resultUnionOwners = [with(StringComparer.Ordinal)];
    private readonly List<UnionInfo> _unionOrder = [];
    private readonly List<string> _structureOrder = [];
    private readonly List<string> _enumOrder = [];
    private readonly List<string> _categories = [];
    private readonly Dictionary<string, Dictionary<string, TypeRef>> _propertyTypes = [with(StringComparer.Ordinal)];

    private const string EmptyObject = "EmptyObject";

    /// <summary>
    /// Gets the number of union types produced by the generation.
    /// </summary>
    public int UnionCount => _unions.Count;

    /// <summary>
    /// Creates an emitter.
    /// </summary>
    /// <param name="meta">The parsed meta model.</param>
    /// <param name="ns">The namespace used for generated code.</param>
    internal Emitter(MetaModel meta, string ns)
    {
        _meta = meta;
        _namespace = ns;
        foreach (var s in meta.Structures)
        {
            _structures[s.Name] = s;
            _structureOrder.Add(s.Name);
            if (!s.Name.StartsWith('_'))
            {
                _typeNames.Add(s.Name);
            }
        }
        foreach (var e in meta.Enumerations)
        {
            _enumerations[e.Name] = e;
            _enumOrder.Add(e.Name);
            _typeNames.Add(e.Name);
        }
        foreach (var a in meta.TypeAliases)
        {
            _aliases[a.Name] = a;
        }
    }
}