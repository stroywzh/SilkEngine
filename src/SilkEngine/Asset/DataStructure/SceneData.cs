using System.Text.Json.Nodes;

namespace SilkEngine.Asset.DataStructure;

/// <summary>Scene content: every entity of the scene plus the next free local id.</summary>
public sealed class SceneData
{
    /// <summary>Scene document version understood by this build.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Document version; must equal <see cref="CurrentSchemaVersion"/>.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Next local entity id to hand out; one greater than the highest used id.</summary>
    public int NextLocalId { get; init; }

    /// <summary>Entities of the scene, in creation order.</summary>
    public List<EntityData> Entities { get; init; } = new();

    /// <summary>Prefab placements declared by the scene; each becomes a scene-owned prefab instance.</summary>
    public List<PrefabInstanceData>? Prefabs { get; init; } = new();
}

/// <summary>One entity of a scene document.</summary>
public sealed class EntityData
{
    /// <summary>Scene-local entity id; 0-based and unique within the scene.</summary>
    public int LocalId { get; init; }

    /// <summary>Local id of the parent entity, or <c>-1</c> for a root entity.</summary>
    public int Parent { get; init; } = -1;

    /// <summary>Local active state of the entity.</summary>
    public bool Active { get; init; } = true;

    /// <summary>Component state keyed by the component registry name.</summary>
    public Dictionary<string, JsonObject> Components { get; init; } = new();
}

/// <summary>Scene table header: entity count, kept for diagnostics and cross-checks.</summary>
public sealed class SceneHeaderData
{
    /// <summary>Number of entities stored in the scene artifact.</summary>
    public int EntityCount { get; init; }
}
