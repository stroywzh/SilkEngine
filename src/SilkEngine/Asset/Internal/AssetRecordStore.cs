using System.Diagnostics.CodeAnalysis;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset.Internal;

/// <summary>
/// Asset state with exactly one owner thread: runtime records, reference counts, deferred release and the single
/// published view snapshot other threads observe. Records are keyed by persistent asset identity.
/// </summary>
/// <remarks>The owner is the engine main loop. A record starts with one store retention and is removed only after
/// the retention and every caller ticket are gone. Other threads only change counters; the owner scans them once per
/// commit, removes a record after its release window elapsed, and publishes ready/retention-released/removed
/// notifications for other subsystems.</remarks>
internal sealed class AssetRecordStore
{
    private readonly Dictionary<AssetGuid, Entry> _byGuid = new();
    private readonly List<AssetHandle> _readyBuffer = new();
    private readonly List<AssetHandle> _retentionReleasedBuffer = new();
    private readonly List<AssetHandle> _removedBuffer = new();

    // Owner-thread clock used by release windows; the asset pump advances it on every pass.
    private double _elapsedMs;

    // Payload leases released by a removal; disposed only after the new snapshot was published.
    private readonly List<PayloadLease> _payloadDisposals = new();

    private IReadOnlyDictionary<AssetGuid, AssetView> _snapshot =
        new Dictionary<AssetGuid, AssetView>();

    private bool _dirty;
    private int _deferredCount;

    internal AssetRecordStore() { }

    /// <summary>Number of assets whose store retention is released and that are waiting for their release window.</summary>
    internal int DeferredCount => Volatile.Read(ref _deferredCount);

    /// <summary>Diagnostics: number of registered records; owner thread only.</summary>
    internal int RecordCount => _byGuid.Count;

    /// <summary>Diagnostics: caller tickets held across every record; owner thread only.</summary>
    internal int LiveTicketCount
    {
        get
        {
            int tickets = 0;
            foreach (Entry entry in _byGuid.Values)
            {
                tickets += entry.Lifetime.TicketCount;
            }

            return tickets;
        }
    }

    // Owner thread: advances the store clock that release windows are measured against.
    internal void Advance(double deltaSeconds)
    {
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0)
            return;

        _elapsedMs += deltaSeconds * 1000.0;
    }

    // Owner thread: reuse a cached asset by identity. A normal cache hit does not add a reference; a record whose
    // retention was released or whose release window started is revived by taking the retention back.
    internal bool TryReuse(AssetGuid guid, [MaybeNullWhen(false)] out IAsset asset)
    {
        asset = null;
        if (!_byGuid.TryGetValue(guid, out Entry? entry))
            return false;

        if (!entry.Lifetime.RetentionCount)
        {
            if (!TryReviveRetention(entry))
                return false;
        }

        if (entry.Lifetime.TotalCount <= 0)
            return false;

        asset = entry.Asset;
        return true;
    }

    internal IAsset Register(AssetGuid guid, AssetDraft draft, out bool added)
    {
        ArgumentNullException.ThrowIfNull(draft);

        if (!guid.IsValid)
        {
            draft.Dispose();
            throw new InvalidOperationException("Asset record requires a valid asset guid.");
        }

        if (_byGuid.TryGetValue(guid, out Entry? existing))
        {
            draft.Dispose();

            // A duplicate load restores the retention whenever it was released; tickets stay as-is.
            if (!existing.Lifetime.RetentionCount)
            {
                TryReviveRetention(existing);
            }

            added = false;
            return existing.Asset;
        }

        IAssetPayload payload = draft.TakePayload();

        var lease = new PayloadLease(payload);
        var lifetime = new AssetLifetime();
        var retention = new AssetRetentionHandle(guid, lifetime);

        IAsset asset;
        try
        {
            asset = draft.AssetFactory(retention);
        }
        catch
        {
            draft.Dispose();
            retention.Dispose();
            lease.Dispose();
            throw;
        }

        if (asset is not AssetBase)
        {
            draft.Dispose();
            retention.Dispose();
            lease.Dispose();
            throw new InvalidOperationException("asset factory must return AssetBase");
        }

        var entry = new Entry(guid, asset, lease, lifetime, retention);
        _byGuid.Add(guid, entry);
        AnnounceReady(entry);
        added = true;

        return asset;
    }

    // Owner thread: releases the store retention and announces it so render-side pins can be released; the record
    // itself stays alive while caller tickets remain. A second unload has nothing left to release.
    internal bool Unload(AssetGuid guid, long nowMs, bool defer, TimeSpan window)
    {
        if (!guid.IsValid || !_byGuid.TryGetValue(guid, out Entry? entry))
            return false;

        if (!entry.Retention.IsValid)
            return false;

        entry.Retention.Dispose();
        _retentionReleasedBuffer.Add(entry.Handle);
        _dirty = true;

        if (entry.Lifetime.TotalCount == 0)
        {
            DeferRemoval(entry, defer ? window : TimeSpan.Zero);
        }

        return true;
    }

    // Owner thread: derives every record's pending action from its current reference counts. Handles only change
    // counters, so this scan is the single place that opens release windows and removes records; the removal fence
    // itself stays atomic.
    internal void Scan()
    {
        if (_byGuid.Count == 0)
            return;

        List<Entry>? due = null;
        foreach (Entry entry in _byGuid.Values)
        {
            if (entry.Lifetime.IsRemoved)
                continue;

            if (entry.Lifetime.TotalCount > 0)
            {
                // A reference arrived inside the release window; keep the record published.
                if (entry.Deferred)
                {
                    CancelDeferred(entry);
                }

                continue;
            }

            if (!entry.Deferred)
            {
                DeferRemoval(entry, TimeSpan.Zero);
            }

            if (entry.DueAtMs <= _elapsedMs)
            {
                (due ??= new List<Entry>()).Add(entry);
            }
        }

        if (due is null)
            return;

        // Removal mutates the dictionary, so it runs after the enumeration.
        foreach (Entry entry in due)
        {
            RemoveEntry(entry);
        }
    }

    /// <summary>Releases every retention the store and its assets still hold; shutdown only.</summary>
    internal void ReleaseAllRetention()
    {
        var entries = new Entry[_byGuid.Count];
        _byGuid.Values.CopyTo(entries, 0);

        foreach (Entry entry in entries)
        {
            if (entry.Lifetime.IsRemoved)
                continue;

            entry.Retention.Dispose();
        }

        // Removals are derived by the scan inside the commit, so the snapshot and payloads settle together.
        Commit();
    }

    /// <summary>Reads one published record; safe to call from any thread.</summary>
    internal bool TryGet(AssetGuid guid, out AssetView view)
    {
        view = default;
        if (!guid.IsValid)
            return false;

        return Volatile.Read(ref _snapshot).TryGetValue(guid, out view);
    }

    /// <summary>Scans records, publishes pending changes, then releases the payloads removed by this pass.</summary>
    /// <remarks>Payload disposal deliberately follows the snapshot publish: readers observing the new snapshot can
    /// never reach a removed record whose lease was already disposed.</remarks>
    internal void Commit()
    {
        Scan();

        if (_dirty)
        {
            PublishPendingChanges();
        }

        FlushPayloadDisposals();
    }

    private void PublishPendingChanges()
    {
        var snapshot = new Dictionary<AssetGuid, AssetView>(_byGuid.Count);
        foreach (Entry entry in _byGuid.Values)
        {
            snapshot[entry.Guid] = new AssetView(
                entry.Handle,
                entry.Asset,
                entry.Payload,
                entry.Lifetime
            );
        }

        // Readers observe the new view before either queue announces it.
        Volatile.Write(ref _snapshot, snapshot);

        foreach (AssetHandle ready in _readyBuffer)
        {
            AssetNotificationStore.Ready.Enqueue(ready);
        }
        _readyBuffer.Clear();

        foreach (AssetHandle retentionReleased in _retentionReleasedBuffer)
        {
            AssetNotificationStore.RetentionReleased.Enqueue(retentionReleased);
        }
        _retentionReleasedBuffer.Clear();

        foreach (AssetHandle removed in _removedBuffer)
        {
            AssetNotificationStore.Removed.Enqueue(removed);
        }
        _removedBuffer.Clear();

        _dirty = false;
    }

    private void FlushPayloadDisposals()
    {
        if (_payloadDisposals.Count == 0)
            return;

        foreach (PayloadLease lease in _payloadDisposals)
        {
            lease.Dispose();
        }

        _payloadDisposals.Clear();
    }

    // Owner thread: restores the retention of a fully released record and republishes it so the render side can
    // bind the asset again. Retrying the retention never replaces the record's lifetime.
    private bool TryReviveRetention(Entry entry)
    {
        if (!entry.Lifetime.TryReviveRetention())
            return false;

        entry.Retention = new AssetRetentionHandle(entry.Guid, entry.Lifetime);

        if (entry.Deferred)
        {
            entry.Deferred = false;
            _deferredCount--;
        }

        entry.DueAtMs = 0;
        AnnounceReady(entry);
        return true;
    }

    private void DeferRemoval(Entry entry, TimeSpan window)
    {
        if (entry.Deferred)
            return;

        entry.DueAtMs = (long)(_elapsedMs + window.TotalMilliseconds);
        entry.Deferred = true;
        _deferredCount++;
    }

    private void CancelDeferred(Entry entry)
    {
        if (!entry.Deferred)
            return;

        entry.Deferred = false;
        entry.DueAtMs = 0;
        _deferredCount--;
    }

    // Publishes the identity so consumers can (re)acquire it after registration or a revival.
    private void AnnounceReady(Entry entry)
    {
        _readyBuffer.Add(entry.Handle);
        _dirty = true;
    }

    private void RemoveEntry(Entry entry)
    {
        if (!_byGuid.TryGetValue(entry.Guid, out Entry? current) || !ReferenceEquals(current, entry))
            return;

        // Latch removal atomically: a reference taken in between keeps the record alive.
        if (!entry.Lifetime.TryMarkRemovedIfUnused())
        {
            CancelDeferred(entry);
            return;
        }

        _byGuid.Remove(entry.Guid);
        _payloadDisposals.Add(entry.Payload);
        _removedBuffer.Add(entry.Handle);
        _dirty = true;
        CancelDeferred(entry);
    }

    private sealed class Entry
    {
        internal Entry(
            AssetGuid guid,
            IAsset asset,
            PayloadLease payload,
            AssetLifetime lifetime,
            AssetHandle retention
        )
        {
            Guid = guid;
            Handle = new AssetIdentityHandle(guid);
            Asset = asset;
            Payload = payload;
            Lifetime = lifetime;
            Retention = retention;
        }

        internal AssetGuid Guid { get; }

        internal AssetHandle Handle { get; }

        internal IAsset Asset { get; }

        internal PayloadLease Payload { get; }

        internal AssetLifetime Lifetime { get; }

        // Store-owned retention; replaced when a released record is revived.
        internal AssetHandle Retention { get; set; }

        // Release deadline on the store clock; meaningful only while Deferred is set.
        internal long DueAtMs { get; set; }

        internal bool Deferred { get; set; }
    }
}
