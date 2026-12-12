using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;

namespace SilkEngine;

/// <summary>Runtime scene asset: the decoded scene document.</summary>
public sealed class Scene : AssetBase
{
    /// <inheritdoc />
    public override string AssetTypeName => AssetConstants.SceneAssetName;

    /// <summary>Creates a scene bound to its store-issued handle and carrying the given document.</summary>
    internal Scene(AssetHandle handle, SceneData data)
        : base(handle)
    {
        Data = data;
    }

    /// <summary>Decoded scene document.</summary>
    public SceneData Data { get; }
}
