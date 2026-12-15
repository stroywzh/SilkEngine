namespace SilkEngine.Asset.DataStructure;

/// <summary>Prefab content: an object graph of entities and their components with exactly one root entity.</summary>
/// <remarks>Uses the same entity/component shape as scenes. A prefab never references another prefab: nesting,
/// variants and overrides are not supported.</remarks>
public sealed class PrefabData
{
    /// <summary>Prefab document version understood by this build.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Document version; must equal <see cref="CurrentSchemaVersion"/>.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Next local entity id to hand out; one greater than the highest used id.</summary>
    public int NextLocalId { get; init; }

    /// <summary>Entities of the prefab, in creation order; exactly one has parent <c>-1</c>.</summary>
    public List<EntityData> Entities { get; init; } = new();
}

/// <summary>One prefab placement declared in a scene document.</summary>
/// <remarks>The runtime artifact stores the prefab asset identity; the editor source document stores a
/// project-relative prefab path and resolves it during import.</remarks>
public sealed class PrefabInstanceData
{
    /// <summary>Prefab asset identity (runtime artifact) or prefab source path (editor source before import).</summary>
    public string Prefab { get; set; } = string.Empty;

    /// <summary>Root node position (three floats); replaces the prefab root's local position.</summary>
    public float[] Position { get; init; } = [0f, 0f, 0f];

    /// <summary>Optional root rotation (four floats, x y z w); omitted keeps the prefab root's authored rotation.</summary>
    public float[]? Rotation { get; init; }

    /// <summary>Optional root scale (three floats); omitted keeps the prefab root's authored scale.</summary>
    public float[]? Scale { get; init; }
}
