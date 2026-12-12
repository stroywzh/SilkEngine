using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset.Payload;

/// <summary>Placeholder payload for assets whose bytes live entirely in the asset itself.</summary>
internal sealed class EmptyPayload : IAssetPayload
{
    public void Dispose() { }
}
