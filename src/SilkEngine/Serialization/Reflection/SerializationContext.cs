using SilkEngine.Asset;

namespace SilkEngine.Serialization.Reflection;

/// <summary>Maps scene objects and assets while the reflection serializer reads or writes one scene.</summary>
/// <remarks>Entity references are local ids (0-based, <c>-1</c> for none); the context resolves them to the
/// instantiated <see cref="GameObject"/> or vice versa. Asset references are collected so the caller can load them
/// eagerly.</remarks>
public sealed class SerializationContext
{
    private readonly Dictionary<GameObject, int> _localIds = new();
    private readonly Dictionary<int, GameObject> _entities = new();
    private readonly List<AssetHandle> _assets = new();
    private readonly HashSet<AssetHandle> _assetSet = new();

    /// <summary>Assets referenced by serialized fields, in first-seen order.</summary>
    public IReadOnlyCollection<AssetHandle> ReferencedAssets => _assets;

    /// <summary>Registers <paramref name="entity"/> under <paramref name="localId"/> in both directions.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="localId"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The id or the entity was already registered.</exception>
    public void MapEntity(int localId, GameObject entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentOutOfRangeException.ThrowIfNegative(localId);

        if (_entities.ContainsKey(localId))
            throw new InvalidOperationException($"Local entity id {localId} is already mapped.");

        if (_localIds.ContainsKey(entity))
            throw new InvalidOperationException("The entity is already mapped to a local id.");

        _entities.Add(localId, entity);
        _localIds.Add(entity, localId);
    }

    /// <summary>Finds the local id of <paramref name="entity"/>.</summary>
    public bool TryGetLocalId(GameObject entity, out int localId)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return _localIds.TryGetValue(entity, out localId);
    }

    /// <summary>Finds the entity registered under <paramref name="localId"/>.</summary>
    public bool TryGetEntity(int localId, out GameObject entity) =>
        _entities.TryGetValue(localId, out entity!);

    /// <summary>Records one referenced asset for eager loading; invalid handles are ignored.</summary>
    public void CollectAssetReference(AssetHandle asset)
    {
        if (asset is not null && asset.IsValid && _assetSet.Add(asset))
            _assets.Add(asset);
    }
}
