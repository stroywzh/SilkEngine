namespace SilkEngine.Asset.Abstractions;

/// <summary>Marker interface for runtime assets.</summary>
public interface IAsset
{
    AssetHandle AssetHandle { get; }
}
