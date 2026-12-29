using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;

namespace SilkEngine.Scenes;

/// <summary>Instantiates prefab object graphs, owns detached prefab instances and pins prefab assets for scenes.</summary>
internal static class PrefabInstantiator
{
    private static readonly List<PrefabInstantiation> s_detachedPrefabs = new();

    /// <summary>Creates a detached prefab instance, registers it and returns its root.</summary>
    internal static GameObject InstantiateDetached(PrefabData data, Vector3 position)
    {
        PrefabInstantiation instance = InstantiateCore(
            data,
            position,
            rotation: null,
            scale: null
        );
        s_detachedPrefabs.Add(instance);
        return instance.Root;
    }

    /// <summary>Instantiates one scene-declared prefab placement; the prefab asset is pinned in the scene's pin set.</summary>
    internal static PrefabInstantiation InstantiatePlaced(
        PrefabInstanceData placement,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins
    )
    {
        if (!AssetHandleCodec.TryParseReference(placement.Prefab, out AssetHandle prefabHandle))
        {
            throw new InvalidDataException(
                $"Prefab placement references an invalid prefab identity '{placement.Prefab}'."
            );
        }

        Prefab prefab = PinPrefab(prefabHandle, pins);
        return InstantiateCore(
            prefab.Data,
            PositionOf(placement.Position, "prefab placement position"),
            placement.Rotation,
            placement.Scale
        );
    }

    /// <summary>Destroys a detached prefab instance and releases the pins its graph owns.</summary>
    internal static void UnloadDetached(GameObject root)
    {
        for (int i = 0; i < s_detachedPrefabs.Count; i++)
        {
            PrefabInstantiation prefab = s_detachedPrefabs[i];
            if (!ReferenceEquals(prefab.Root, root))
                continue;

            s_detachedPrefabs.RemoveAt(i);
            prefab.Rollback();
            return;
        }

        throw new ArgumentException(
            "The GameObject is not a detached prefab instance created by Scene.",
            nameof(root)
        );
    }

    private static PrefabInstantiation InstantiateCore(
        PrefabData data,
        Vector3 position,
        float[]? rotation,
        float[]? scale
    )
    {
        ArgumentNullException.ThrowIfNull(data);
        int rootLocalId = SceneGraphValidator.ValidatePrefab(
            data,
            "Prefab",
            static message => new InvalidDataException(message)
        );

        SceneAssembly assembly = SceneAssembly.Assemble(data.Entities);
        try
        {
            ApplyRootPlacement(assembly.ByLocalId, rootLocalId, position, rotation, scale);
            return new PrefabInstantiation(
                assembly.ByLocalId[rootLocalId],
                assembly.Entities,
                assembly.Pins
            );
        }
        catch
        {
            assembly.Rollback();
            throw;
        }
    }

    // The prefab asset is pinned by the owning scene, shared by every placement of the same prefab.
    private static Prefab PinPrefab(
        AssetHandle prefabHandle,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins
    )
    {
        if (pins.TryGetValue(prefabHandle, out AssetHandle<IAsset>? existing))
        {
            if (existing.Asset is Prefab existingPrefab)
                return existingPrefab;

            throw new InvalidDataException(
                $"Asset '{prefabHandle}' referenced as a prefab is a '{existing.Asset.GetType().Name}'."
            );
        }

        AssetHandle<IAsset> pin = AssetSystemHost.LoadHandle(prefabHandle);
        try
        {
            if (pin.Asset is not Prefab prefab)
            {
                throw new InvalidDataException(
                    $"Asset '{prefabHandle}' referenced as a prefab is a '{pin.Asset.GetType().Name}'."
                );
            }

            pins.Add(prefabHandle, pin);
            return prefab;
        }
        catch
        {
            pin.Dispose();
            throw;
        }
    }

    private static void ApplyRootPlacement(
        Dictionary<int, GameObject> byLocalId,
        int rootLocalId,
        Vector3 position,
        float[]? rotation,
        float[]? scale
    )
    {
        Transform root = byLocalId[rootLocalId].Transform;
        root.LocalPosition = position;

        if (rotation is not null)
            root.LocalRotation = new Quaternion(rotation[0], rotation[1], rotation[2], rotation[3]);
        if (scale is not null)
            root.LocalScale = new Vector3(scale[0], scale[1], scale[2]);
    }

    private static Vector3 PositionOf(float[]? values, string path)
    {
        if (values is null || values.Length != 3)
            throw new InvalidDataException($"{path} must have three components.");

        return new Vector3(values[0], values[1], values[2]);
    }

    /// <summary>Entities and pins of one instantiated prefab; merged into a scene or rolled back.</summary>
    internal sealed class PrefabInstantiation
    {
        internal PrefabInstantiation(
            GameObject root,
            List<GameObject> entities,
            Dictionary<AssetHandle, AssetHandle<IAsset>> pins
        )
        {
            Root = root;
            Entities = entities;
            Pins = pins;
        }

        internal GameObject Root { get; }

        internal List<GameObject> Entities { get; }

        internal Dictionary<AssetHandle, AssetHandle<IAsset>> Pins { get; }

        /// <summary>Moves the entities and pins into the owning scene; duplicate pins are released.</summary>
        internal void MergeInto(
            List<GameObject> sceneEntities,
            Dictionary<AssetHandle, AssetHandle<IAsset>> scenePins
        )
        {
            sceneEntities.AddRange(Entities);
            Entities.Clear();

            foreach (KeyValuePair<AssetHandle, AssetHandle<IAsset>> entry in Pins)
            {
                if (scenePins.ContainsKey(entry.Key))
                    entry.Value.Dispose();
                else
                    scenePins.Add(entry.Key, entry.Value);
            }

            Pins.Clear();
        }

        /// <summary>Destroys the prefab's entities and releases the pins it still owns.</summary>
        internal void Rollback() => SceneAssembly.Rollback(Entities, Pins);
    }
}
