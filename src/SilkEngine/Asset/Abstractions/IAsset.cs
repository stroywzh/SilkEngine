namespace SilkEngine.Asset.Abstractions;

/// <summary>Marker interface for runtime assets.</summary>
public interface IAsset
{
    /// <summary>Persistent asset identity.</summary>
    AssetGuid Guid { get; }
}
