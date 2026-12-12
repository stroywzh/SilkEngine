using System.Diagnostics.CodeAnalysis;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Core.AssetSystem.Runtime;

/// <summary>The render side's single entry point for consuming loaded assets.</summary>
/// <remarks>Ready, retention-released and removed notifications, borrowed asset reads and render pins
/// (<see cref="AssetHandle{T}"/>) all pass through here; render-side code never touches the store or dispatcher
/// directly. A render pin is an ordinary caller ticket, so holding it keeps the record alive.</remarks>
internal sealed class AssetRenderBridge
{
    /// <summary>Process-wide bridge used by the engine runtime table.</summary>
    internal static AssetRenderBridge Instance { get; } = new();

    private AssetRenderBridge() { }

    internal bool TryTakeReady(out AssetGuid guid) => AssetNotificationStore.TryTakeReady(out guid);

    internal bool TryTakeRetentionReleased(out AssetGuid guid) =>
        AssetNotificationStore.TryTakeRetentionReleased(out guid);

    internal bool TryTakeRemoved(out AssetGuid guid) => AssetNotificationStore.TryTakeRemoved(out guid);

    internal bool TryGetRenderAsset(AssetGuid guid, [MaybeNullWhen(false)] out IAsset asset)
    {
        if (AssetSystemHost.Store.TryGet(guid, out AssetView view))
        {
            asset = view.Asset;
            return true;
        }

        asset = null!;
        return false;
    }

    internal bool TryGetView(AssetGuid guid, out AssetView view) =>
        AssetSystemHost.Store.TryGet(guid, out view);

    /// <summary>Takes one render pin (caller ticket); the caller must dispose it to release the record.</summary>
    internal bool TryAcquireHandle(
        AssetGuid guid,
        [MaybeNullWhen(false)] out AssetHandle<IAsset> handle
    )
    {
        handle = AssetSystemHost.TryAcquireHandle<IAsset>(guid);
        return handle is not null;
    }

    internal bool IsRetentionHeld(AssetGuid guid) =>
        TryGetView(guid, out AssetView view) && view.Lifetime.RetentionCount;

    /// <summary>Admitted load requests that have not completed yet: queued plus in-flight decodes.</summary>
    internal int PendingCount => AssetSystemHost.Dispatcher.PendingCount;

    /// <summary>Assets inside their release window plus ready identities the render side has not taken yet.</summary>
    internal int PendingReleaseCount =>
        AssetSystemHost.Store.DeferredCount + AssetNotificationStore.Ready.Count;
}
