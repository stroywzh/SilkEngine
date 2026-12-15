using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;

namespace SilkEngine;

/// <summary>Runtime shader asset: the decoded vertex and fragment source, not compiled.</summary>
public sealed class Shader : AssetBase
{
    /// <inheritdoc />
    public override string AssetTypeName => AssetConstants.ShaderAssetName;

    /// <summary>Creates a shader bound to its store-issued handle and carrying the given source.</summary>
    internal Shader(AssetHandle handle, ShaderData data)
        : base(handle)
    {
        Data = data;
    }

    /// <summary>Decoded shader source document.</summary>
    public ShaderData Data { get; }
}
