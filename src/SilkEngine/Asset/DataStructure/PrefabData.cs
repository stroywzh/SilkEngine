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
