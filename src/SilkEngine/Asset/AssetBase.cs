using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset;

/// <summary>Base type for engine runtime assets: persistent identity plus the store record's lifetime.</summary>
/// <remarks>A plain class keeps derived assets from synthesizing record value equality over mutable fields
/// (arrays, descriptors). The store creates and owns the retention handle; the asset only reads the identity and
/// lifetime from it, so it never keeps its own record alive.</remarks>
public abstract class AssetBase : IAsset
{
    private readonly AssetHandle _retention;

    /// <summary>Creates an asset bound to its store-issued retention handle.</summary>
    protected AssetBase(AssetHandle retention)
    {
        ArgumentNullException.ThrowIfNull(retention);
        if (retention.Lifetime is null)
            throw new InvalidOperationException("An asset requires an owning retention handle.");

        _retention = retention;
        AssetHandle = new AssetHandle<IAsset>(retention.Id);
    }

    /// <summary>Content-side catalog type name of this runtime asset.</summary>
    public abstract string AssetTypeName { get; }

    /// <summary>Runtime identity of this asset; disposing this reference does not release the asset.</summary>
    public AssetHandle AssetHandle { get; }

    /// <summary>Persistent identity; asset-system implementation only.</summary>
    internal AssetGuid Guid => AssetHandle.Id;

    /// <summary>Reference counts of the store record; caller tickets are taken from it.</summary>
    internal AssetLifetime Lifetime => _retention.Lifetime!;
}
