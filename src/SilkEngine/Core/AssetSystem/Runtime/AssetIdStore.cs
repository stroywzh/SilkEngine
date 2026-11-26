using System.Collections.Concurrent;
using SilkEngine.Asset;

namespace SilkEngine.Core.AssetSystem;

internal static class AssetIdStore
{
    private static readonly ConcurrentQueue<AssetId> _ready = new();
    private static readonly ConcurrentQueue<AssetId> _released = new();
    private static readonly ConcurrentQueue<AssetId> _pinReleased = new();

    /// <summary>Ready ids, owned by the store and drained by the render thread.</summary>
    internal static ConcurrentQueue<AssetId> Ready => _ready;

    /// <summary>Released ids, owned by the store and drained by the render thread.</summary>
    internal static ConcurrentQueue<AssetId> Released => _released;

    /// <summary>Ids whose cache pin was released while render references remain; drained by the render thread.</summary>
    internal static ConcurrentQueue<AssetId> PinReleased => _pinReleased;

    internal static bool TryTakeReady(out AssetId assetId) => _ready.TryDequeue(out assetId);

    internal static bool TryTakeReleased(out AssetId assetId) => _released.TryDequeue(out assetId);

    internal static bool TryTakePinReleased(out AssetId assetId) =>
        _pinReleased.TryDequeue(out assetId);
}
