using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Scripting;

/// <summary>A loaded scene instance: the entities it created and the assets it keeps pinned.</summary>
/// <remarks>Created by <see cref="SceneManager"/> on the main thread. Disposing destroys every entity it created
/// and releases the eager asset pins; it does not touch entities created by other scenes.</remarks>
public sealed class SceneInstance : IDisposable
{
    private readonly List<GameObject> _entities;
    private readonly Dictionary<int, GameObject> _byLocalId;
    private readonly Dictionary<AssetGuid, AssetHandle<IAsset>> _pins;
    private int _disposed;

    internal SceneInstance(
        List<GameObject> entities,
        Dictionary<int, GameObject> byLocalId,
        Dictionary<AssetGuid, AssetHandle<IAsset>> pins
    )
    {
        _entities = entities;
        _byLocalId = byLocalId;
        _pins = pins;
    }

    /// <summary>Entities created by this instance, in scene document order.</summary>
    public IReadOnlyList<GameObject> Entities => _entities;

    /// <summary>Assets held by this instance's eager loader pins.</summary>
    public IReadOnlyCollection<AssetGuid> PinnedAssets => _pins.Keys;

    /// <summary>Resolves an entity by its scene-local id.</summary>
    /// <returns><c>true</c> when this instance created an entity with that id.</returns>
    public bool TryGetEntity(int localId, out GameObject entity) =>
        _byLocalId.TryGetValue(localId, out entity!);

    /// <summary>Destroys the created entities and releases every asset pin; a second call does nothing.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        for (int i = _entities.Count - 1; i >= 0; i--)
        {
            GameObject entity = _entities[i];

            // An entity destroyed by game code is gone from the store; a recycled id must not hit a new object.
            if (ReferenceEquals(GameObject.Find(entity.Id), entity))
                GameObject.DestroyImmediate(entity);
        }

        _entities.Clear();
        _byLocalId.Clear();

        foreach (AssetHandle<IAsset> pin in _pins.Values)
            pin.Dispose();

        _pins.Clear();
    }
}
