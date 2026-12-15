using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;

namespace SilkEngine;

/// <summary>Runtime scene asset: the decoded scene document.</summary>
public sealed class SceneAsset : AssetBase
{
    /// <inheritdoc />
    public override string AssetTypeName => AssetConstants.SceneAssetName;

    /// <summary>Creates a scene asset bound to its store-issued handle and carrying the given document.</summary>
    internal SceneAsset(AssetHandle handle, SceneData data)
        : base(handle)
    {
        Data = data;
    }

    /// <summary>Decoded scene document.</summary>
    public SceneData Data { get; }
}
