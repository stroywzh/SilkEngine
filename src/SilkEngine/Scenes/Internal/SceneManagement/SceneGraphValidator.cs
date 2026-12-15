using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;

namespace SilkEngine.Scenes;

/// <summary>How a prefab placement's <c>Prefab</c> field is interpreted.</summary>
internal enum PrefabReferenceMode
{
    /// <summary>Editor source document: a project-relative prefab path, resolved during import.</summary>
    SourcePath = 0,

    /// <summary>Runtime artifact: the prefab asset GUID.</summary>
    Guid = 1,
}

/// <summary>Single shared validation of scene and prefab documents.</summary>
/// <remarks>
/// Callers supply the exception they expect: the editor and the instantiation path use
/// <see cref="InvalidDataException"/>, artifact loading wraps the same rules in an <see cref="AssetLoadException"/>.
/// </remarks>
internal static class SceneGraphValidator
{
    /// <summary>Validates a scene document: its entity graph and its prefab placements.</summary>
    /// <param name="data">Scene document to validate.</param>
    /// <param name="subject">Document description used in error messages, for example <c>Scene 'Assets/a.scene'</c>.</param>
    /// <param name="prefabReferenceMode">Whether placements hold source paths or artifact identities.</param>
    /// <param name="invalid">Creates the exception thrown for the first violation.</param>
    public static void ValidateScene(
        SceneData data,
        string subject,
        PrefabReferenceMode prefabReferenceMode,
        Func<string, Exception> invalid
    )
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(invalid);

        ValidateEntityGraph(
            subject,
            data.SchemaVersion,
            SceneData.CurrentSchemaVersion,
            data.NextLocalId,
            data.Entities,
            invalid,
            requireSingleRoot: false
        );
        ValidatePrefabPlacements(subject, data.Prefabs, prefabReferenceMode, invalid);
    }

    /// <summary>Validates a prefab document and returns its single root local id.</summary>
    /// <param name="data">Prefab document to validate.</param>
    /// <param name="subject">Document description used in error messages.</param>
    /// <param name="invalid">Creates the exception thrown for the first violation.</param>
    public static int ValidatePrefab(
        PrefabData data,
        string subject,
        Func<string, Exception> invalid
    )
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(invalid);

        return ValidateEntityGraph(
            subject,
            data.SchemaVersion,
            PrefabData.CurrentSchemaVersion,
            data.NextLocalId,
            data.Entities,
            invalid,
            requireSingleRoot: true
        );
    }

    /// <summary>Validates one entity graph and returns the root local id when a single root is required.</summary>
    /// <param name="subject">Document description used in error messages.</param>
    /// <param name="schemaVersion">Schema version declared by the document.</param>
    /// <param name="expectedSchemaVersion">Schema version understood by this build.</param>
    /// <param name="nextLocalId">Next free local entity id.</param>
    /// <param name="entities">Entity list; must not be missing.</param>
    /// <param name="invalid">Creates the exception thrown for the first violation.</param>
    /// <param name="requireSingleRoot">Whether the graph must contain exactly one root entity.</param>
    public static int ValidateEntityGraph(
        string subject,
        int schemaVersion,
        int expectedSchemaVersion,
        int nextLocalId,
        List<EntityData>? entities,
        Func<string, Exception> invalid,
        bool requireSingleRoot = false
    )
    {
        ArgumentNullException.ThrowIfNull(invalid);

        if (schemaVersion != expectedSchemaVersion)
            throw invalid(
                $"{subject} uses unsupported schemaVersion {schemaVersion} (expected {expectedSchemaVersion})."
            );

        if (nextLocalId < 0)
            throw invalid($"{subject} has negative nextLocalId {nextLocalId}.");

        if (entities is null)
            throw invalid($"{subject} has no entity list.");

        var declared = new Dictionary<int, EntityData>(entities.Count);
        foreach (EntityData entity in entities)
        {
            if (entity is null)
                throw invalid($"{subject} contains a missing entity.");

            if (entity.Components is null)
                throw invalid($"{subject} entity {entity.LocalId} has no component map.");

            if (entity.LocalId < 0 || entity.LocalId >= nextLocalId)
                throw invalid(
                    $"{subject} entity id {entity.LocalId} is outside [0, {nextLocalId})."
                );

            if (!declared.TryAdd(entity.LocalId, entity))
                throw invalid($"{subject} reuses local entity id {entity.LocalId}.");
        }

        int rootLocalId = -1;
        foreach (EntityData entity in entities)
        {
            if (entity.Parent == -1)
            {
                if (rootLocalId == -1)
                {
                    rootLocalId = entity.LocalId;
                }
                else if (requireSingleRoot)
                {
                    throw invalid(
                        $"{subject} must have exactly one root entity; found another at {entity.LocalId}."
                    );
                }

                continue;
            }

            if (!declared.ContainsKey(entity.Parent))
                throw invalid(
                    $"{subject} entity {entity.LocalId} references missing parent {entity.Parent}."
                );

            // Walk to the root; a repeated id means the parent chain loops.
            var visited = new HashSet<int>();
            for (int current = entity.LocalId; current != -1; )
            {
                if (!visited.Add(current))
                    throw invalid(
                        $"{subject} entity {entity.LocalId} has a cyclic parent chain."
                    );

                current = declared[current].Parent;
            }
        }

        if (requireSingleRoot && rootLocalId == -1)
            throw invalid($"{subject} must have exactly one root entity; found none.");

        return requireSingleRoot ? rootLocalId : -1;
    }

    private static void ValidatePrefabPlacements(
        string subject,
        List<PrefabInstanceData>? placements,
        PrefabReferenceMode referenceMode,
        Func<string, Exception> invalid
    )
    {
        if (placements is null)
            return;

        for (int i = 0; i < placements.Count; i++)
        {
            PrefabInstanceData? placement = placements[i];
            if (placement is null)
                throw invalid($"{subject} prefab placement {i} is missing.");

            ValidatePrefabReference(subject, i, placement, referenceMode, invalid);

            ValidateFloats(
                subject,
                placement.Position,
                3,
                $"prefab placement {i} position",
                invalid
            );

            if (placement.Rotation is not null)
            {
                ValidateFloats(
                    subject,
                    placement.Rotation,
                    4,
                    $"prefab placement {i} rotation",
                    invalid
                );
            }

            if (placement.Scale is not null)
            {
                ValidateFloats(
                    subject,
                    placement.Scale,
                    3,
                    $"prefab placement {i} scale",
                    invalid
                );
            }
        }
    }

    private static void ValidatePrefabReference(
        string subject,
        int index,
        PrefabInstanceData placement,
        PrefabReferenceMode referenceMode,
        Func<string, Exception> invalid
    )
    {
        if (referenceMode == PrefabReferenceMode.SourcePath)
        {
            if (string.IsNullOrWhiteSpace(placement.Prefab))
                throw invalid(
                    $"{subject} prefab placement {index} must reference a prefab path."
                );

            return;
        }

        if (!AssetGuid.TryParse(placement.Prefab, out AssetGuid guid) || !guid.IsValid)
            throw invalid(
                $"{subject} prefab placement {index} has an invalid prefab identity '{placement.Prefab}'."
            );
    }

    private static void ValidateFloats(
        string subject,
        float[]? values,
        int count,
        string path,
        Func<string, Exception> invalid
    )
    {
        if (values is null || values.Length != count)
            throw invalid($"{subject} {path} must have {count} components.");

        foreach (float value in values)
        {
            if (!float.IsFinite(value))
                throw invalid($"{subject} {path} must contain finite numbers.");
        }
    }
}
