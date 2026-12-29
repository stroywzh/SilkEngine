using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset;

/// <summary>Published runtime record: the asset, its record-owned payload lease and its lifetime.</summary>
internal readonly record struct AssetView(
    AssetHandle Handle,
    IAsset Asset,
    PayloadLease Payload,
    AssetLifetime Lifetime
);
