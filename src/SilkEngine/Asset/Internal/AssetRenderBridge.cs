using System.Diagnostics.CodeAnalysis;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset.Internal;

/// <summary>The render side's single entry point for consuming loaded assets.</summary>
/// <remarks>Ready, retention-released and removed notifications, borrowed asset reads and render pins
/// (<see cref="AssetHandle{T}"/>) all pass through here; render-side code never touches the store or dispatcher
/// directly. A render pin is an ordinary caller ticket, so holding it keeps the record alive.</remarks>
internal sealed class AssetRenderBridge
{
    internal AssetRenderBridge() { }

    internal bool TryTakeReady(out AssetHandle handle) =>
        AssetNotificationStore.TryTakeReady(out handle);

    internal bool TryTakeRetentionReleased(out AssetHandle handle) =>
        AssetNotificationStore.TryTakeRetentionReleased(out handle);

    internal bool TryTakeRemoved(out AssetHandle handle) =>
        AssetNotificationStore.TryTakeRemoved(out handle);

    internal bool TryGetRenderAsset(AssetHandle handle, [MaybeNullWhen(false)] out IAsset asset)
    {
        if (AssetSystemHost.Store.TryGet(handle.Id, out AssetView view))
        {
            asset = view.Asset;
            return true;
        }

        asset = null!;
        return false;
    }

    internal bool TryGetView(AssetHandle handle, out AssetView view) =>
        AssetSystemHost.Store.TryGet(handle.Id, out view);

    /// <summary>Takes one render pin (caller ticket); the caller must dispose it to release the record.</summary>
    internal bool TryAcquirePin(
        AssetHandle asset,
        [MaybeNullWhen(false)] out AssetHandle<IAsset> handle
    )
    {
        handle = AssetSystemHost.TryAcquireRenderPin<IAsset>(asset.Id);
        return handle is not null;
    }

    internal bool IsRetentionHeld(AssetHandle handle) =>
        TryGetView(handle, out AssetView view) && view.Lifetime.RetentionCount;

    /// <summary>Admitted load requests that have not completed yet: queued plus in-flight decodes.</summary>
    internal int PendingCount => AssetSystemHost.Dispatcher.PendingCount;

    /// <summary>Assets inside their release window plus ready identities the render side has not taken yet.</summary>
    internal int PendingReleaseCount =>
        AssetSystemHost.Store.DeferredCount + AssetNotificationStore.Ready.Count;
}
