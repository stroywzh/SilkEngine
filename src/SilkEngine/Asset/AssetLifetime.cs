namespace SilkEngine.Asset;

/// <summary>Reference counts of one registered asset: the store retention plus caller tickets.</summary>
/// <remarks>All counters change under one lock so the store's owner thread can decide removal atomically.
/// A record is removable only while both counters are zero; <see cref="TryMarkRemovedIfUnused"/> latches that
/// decision and fails when a reference arrived first. Tickets never consume the retention. The retention starts
/// held by the store; only its unload/shutdown path releases it, and a cache hit revives it through
/// <see cref="TryReviveRetention"/>.</remarks>
internal sealed class AssetLifetime
{
    private readonly object _gate = new();
    private int _retention = 1;
    private int _tickets;
    private bool _removed;

    /// <summary>Total references: store retention plus caller tickets.</summary>
    internal int TotalCount
    {
        get
        {
            lock (_gate)
                return _retention + _tickets;
        }
    }

    /// <summary>True while the store retention is held; only the store's unload/shutdown path releases it.</summary>
    internal bool RetentionCount
    {
        get
        {
            lock (_gate)
                return _retention != 0;
        }
    }

    /// <summary>Diagnostics: number of caller tickets currently held.</summary>
    internal int TicketCount
    {
        get
        {
            lock (_gate)
                return _tickets;
        }
    }

    /// <summary>True once the record was latched as removed; no reference can be taken afterwards.</summary>
    internal bool IsRemoved
    {
        get
        {
            lock (_gate)
                return _removed;
        }
    }

    /// <summary>Takes one caller ticket; fails after removal.</summary>
    internal bool AddTicketCount()
    {
        lock (_gate)
        {
            if (_removed)
                return false;

            _tickets++;
            return true;
        }
    }

    /// <summary>Takes one render pin; fails after removal or after the store retention was released.</summary>
    internal bool TryAddRenderTicket()
    {
        lock (_gate)
        {
            if (_removed || _retention == 0)
                return false;

            _tickets++;
            return true;
        }
    }

    /// <summary>Restores the store retention after a load revived a fully or partly released record.</summary>
    internal bool TryReviveRetention()
    {
        lock (_gate)
        {
            if (_removed || _retention != 0)
                return false;

            _retention = 1;
            return true;
        }
    }

    /// <summary>Releases the store retention; fails when it was already released or the record was removed.</summary>
    internal bool ReleaseRetention()
    {
        lock (_gate)
        {
            if (_removed || _retention == 0)
                return false;

            _retention = 0;
            return true;
        }
    }

    /// <summary>Releases one caller ticket; fails when none is held or the record was removed.</summary>
    internal bool ReleaseTicket()
    {
        lock (_gate)
        {
            if (_removed || _tickets == 0)
                return false;

            _tickets--;
            return true;
        }
    }

    /// <summary>Latches removal when every counter is zero; returns false when a reference is still held.</summary>
    internal bool TryMarkRemovedIfUnused()
    {
        lock (_gate)
        {
            if (_removed || _retention != 0 || _tickets != 0)
                return false;

            _removed = true;
            return true;
        }
    }
}
