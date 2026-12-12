using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset;

/// <summary>A reference to an asset carried by serialized scene data.</summary>
public interface IAssetRef
{
    /// <summary>Identity of the referenced asset.</summary>
    AssetGuid AssetId { get; }
}

/// <summary>Typed asset reference read and written by the reflection serializer.</summary>
/// <remarks>The JSON form is <c>{ "asset": "&lt;guid N&gt;" }</c>. The reference does not keep the asset loaded;
/// the scene instance owns the eager loader pins.</remarks>
public readonly struct AssetRef<T> : IAssetRef
    where T : IAsset
{
    /// <summary>Creates a reference to <paramref name="assetId"/>.</summary>
    public AssetRef(AssetGuid assetId) => AssetId = assetId;

    /// <inheritdoc />
    public AssetGuid AssetId { get; }

    /// <summary>Whether <see cref="AssetId"/> names an asset.</summary>
    public bool IsValid => AssetId.IsValid;

    public override string ToString() => AssetId.ToString();
}
