using System.Collections.Concurrent;
using SilkEngine.Asset;

namespace SilkEngine.Core.AssetSystem;

/// <summary>Ready/retention-released/removed notifications handed from the asset store to the render side.</summary>
internal static class AssetNotificationStore
{
    private static readonly ConcurrentQueue<AssetGuid> _ready = new();
    private static readonly ConcurrentQueue<AssetGuid> _retentionReleased = new();
    private static readonly ConcurrentQueue<AssetGuid> _removed = new();

    /// <summary>Ready identities, owned by the store and drained by the render thread.</summary>
    internal static ConcurrentQueue<AssetGuid> Ready => _ready;

    /// <summary>Identities whose store retention was released; the record may still hold caller tickets.</summary>
    internal static ConcurrentQueue<AssetGuid> RetentionReleased => _retentionReleased;

    /// <summary>Identities whose record left the snapshot; no reference remains for them.</summary>
    internal static ConcurrentQueue<AssetGuid> Removed => _removed;

    internal static bool TryTakeReady(out AssetGuid guid) => _ready.TryDequeue(out guid);

    internal static bool TryTakeRetentionReleased(out AssetGuid guid) =>
        _retentionReleased.TryDequeue(out guid);

    internal static bool TryTakeRemoved(out AssetGuid guid) => _removed.TryDequeue(out guid);
}
