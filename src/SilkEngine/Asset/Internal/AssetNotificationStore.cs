using System.Collections.Concurrent;
using SilkEngine.Asset;

namespace SilkEngine.Asset.Internal;

/// <summary>Ready/retention-released/removed notifications handed from the asset store to the render side.</summary>
internal static class AssetNotificationStore
{
    private static readonly ConcurrentQueue<AssetHandle> _ready = new();
    private static readonly ConcurrentQueue<AssetHandle> _retentionReleased = new();
    private static readonly ConcurrentQueue<AssetHandle> _removed = new();

    /// <summary>Ready identities, owned by the store and drained by the render thread.</summary>
    internal static ConcurrentQueue<AssetHandle> Ready => _ready;

    /// <summary>Identities whose store retention was released; the record may still hold caller tickets.</summary>
    internal static ConcurrentQueue<AssetHandle> RetentionReleased => _retentionReleased;

    /// <summary>Identities whose record left the snapshot; no reference remains for them.</summary>
    internal static ConcurrentQueue<AssetHandle> Removed => _removed;

    internal static bool TryTakeReady(out AssetHandle handle) => _ready.TryDequeue(out handle!);

    internal static bool TryTakeRetentionReleased(out AssetHandle handle) =>
        _retentionReleased.TryDequeue(out handle!);

    internal static bool TryTakeRemoved(out AssetHandle handle) => _removed.TryDequeue(out handle!);
}
