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
