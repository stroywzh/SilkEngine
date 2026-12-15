using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;

namespace SilkEngine;

/// <summary>Runtime prefab asset: the decoded object graph to instantiate.</summary>
public sealed class Prefab : AssetBase
{
    /// <inheritdoc />
    public override string AssetTypeName => AssetConstants.PrefabAssetName;

    /// <summary>Creates a prefab bound to its store-issued handle and carrying the given object graph.</summary>
    internal Prefab(AssetHandle handle, PrefabData data)
        : base(handle)
    {
        Data = data;
    }

    /// <summary>Decoded prefab object graph.</summary>
    public PrefabData Data { get; }
}
