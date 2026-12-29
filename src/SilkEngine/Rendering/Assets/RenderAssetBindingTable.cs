using System.Collections.Concurrent;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Internal;

namespace SilkEngine.Rendering.Assets;

/// <summary>Render-thread table of device bindings for loaded assets; owns and releases every binding it creates.</summary>
/// <remarks>Bindings are keyed by asset identity, and each adopted asset keeps an <see cref="AssetHandle{T}"/>
/// render pin alive until its binding is retired; pipelines and scene code only exchange
/// <see cref="RenderHandle"/> values. Concrete uploaders and any fallback policy are supplied by the composition
/// root. Only device contract failures escape into the render loop and fail the frame.</remarks>
internal sealed class RenderAssetBindingTable : IRenderResourceTable
{
    private readonly AssetRenderBridge _source;
    private readonly object _gate = new();
    private readonly RenderBindingStore _store;
    private readonly AssetUploadScheduler _scheduler;
    private readonly IAssetUploadHost _uploadHost;
    private readonly Dictionary<AssetHandle, AssetHandle<IAsset>> _pins = new();
    private readonly HashSet<AssetHandle> _reportedMissingShaderBindings = new();
    private readonly ConcurrentQueue<RenderHandle> _added = new();
    private readonly ConcurrentQueue<RenderHandle> _removed = new();

    private IRenderDevice? _device;
    private bool _disposed;
    private int _destroyFailures;
    private int _uploadFailures;
    private int _dropped;
    private int _budgetDeferred;

    /// <summary>Creates a table over the shared asset bridge and an explicit uploader set.</summary>
    internal RenderAssetBindingTable(IEnumerable<IAssetUploader> uploaders)
        : this(new AssetRenderBridge(), uploaders) { }

    /// <summary>Creates a table over an explicit bridge and uploader set.</summary>
    /// <exception cref="ArgumentException">Two uploaders register the same asset type.</exception>
    internal RenderAssetBindingTable(
        AssetRenderBridge source,
        IEnumerable<IAssetUploader> uploaders
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(uploaders);

        _source = source;
        _store = new RenderBindingStore(_gate);
        _scheduler = new AssetUploadScheduler(_gate, uploaders);
        _uploadHost = new UploadHost(this);
    }

    /// <inheritdoc />
    public int BoundCount => _store.BoundCount;

    /// <inheritdoc />
    public int PendingCount => _scheduler.PendingCount;

    /// <inheritdoc />
    public int FailedCount => _scheduler.FailedCount;

    /// <summary>Upload attempts that reported unusable data.</summary>
    internal int UploadFailureCount => Volatile.Read(ref _uploadFailures);

    /// <summary>Bindings whose destroy call threw; the handle was retired and the reference returned anyway.</summary>
    internal int DestroyFailureCount => Volatile.Read(ref _destroyFailures);

    /// <summary>Pending ids discarded because the asset or its render reference was unavailable.</summary>
    internal int DroppedCount => Volatile.Read(ref _dropped);

    /// <summary>Pending ids the last Drain left for a later frame because of the upload budget.</summary>
    internal int BudgetDeferredCount => Volatile.Read(ref _budgetDeferred);

    /// <summary>Releases bindings, adopts ready ids and uploads pending assets within the per-frame budget.</summary>
    /// <remarks>Render thread only; call once per frame before recording. The first call records the device, and
    /// later calls with a different device throw <see cref="InvalidOperationException"/>. Device contract failures
    /// propagate to the caller and fail the frame.</remarks>
    public void Drain(IRenderDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureDevice(device);

        // Order invariant: RetentionReleased → Removed → Ready. A retention release is applied before a revival
        // can re-announce the same identity, so one asset's binding is never retired after being adopted again.
        DrainRetentionReleased(device);
        DrainRemoved(device);
        AdoptReady(device);
        UploadPending(device);
    }

    /// <inheritdoc />
    public bool IsValid(RenderHandle handle) => _store.IsValid(handle);

    /// <inheritdoc />
    public bool TryGetBinding<T>(RenderHandle handle, out T binding)
        where T : class, IRuntimeBinding => _store.TryGetBinding(handle, out binding);

    /// <inheritdoc />
    public bool TryTakeAdded(out RenderHandle handle) => _added.TryDequeue(out handle);

    /// <inheritdoc />
    public bool TryTakeRemoved(out RenderHandle handle) => _removed.TryDequeue(out handle);

    /// <inheritdoc />
    public int CollectBindings<T>(List<T> destination)
        where T : class, IRuntimeBinding => _store.CollectBindings(destination);

    /// <inheritdoc />
    public bool TryGetBinding<T>(AssetHandle assetHandle, out T binding)
        where T : class, IRuntimeBinding
    {
        if (_store.TryGetBinding(assetHandle, out binding))
            return true;

        if (typeof(T) == typeof(IShaderResource))
            ReportMissingShaderBinding(assetHandle);

        return false;
    }

    /// <summary>Retires one handle and releases its render pin; the asset is not queued for another upload.</summary>
    /// <returns><c>true</c> when the handle was live; otherwise nothing changes.</returns>
    /// <remarks>Render thread only. The binding is destroyed and textures fall back to the shared white texture.
    /// Recovery is an unload followed by a load (<see cref="Assets.Unload"/> + <see cref="Assets.Load{T}(string)"/>).</remarks>
    public bool Invalidate(RenderHandle handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (
            !_store.TryTakeByHandle(
                handle,
                out AssetHandle assetHandle,
                out IRuntimeBinding binding,
                out bool owned
            )
        )
            return false;

        DestroyQuietly(_device!, binding, owned);
        _removed.Enqueue(handle);
        DropPin(assetHandle);

        // No retry: record the failure; a later Unload + Load recovers the asset.
        _scheduler.TryMarkFailed(assetHandle, "the render side invalidated the binding");

        return true;
    }

    /// <summary>Destroys every binding, then clears the table; later calls do nothing.</summary>
    /// <remarks>Render thread only. A destroy failure is logged and skipped so the remaining bindings still release.
    /// A destroy failure never keeps a handle alive. Render pins are disposed after every binding is gone.</remarks>
    public void Dispose(IRenderDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (_disposed)
            return;

        EnsureDevice(device);
        _disposed = true;

        List<(AssetHandle Handle, IRuntimeBinding Binding, bool Owned)> teardown;
        int pins;
        List<AssetHandle<IAsset>>? pinHandles = null;
        int failed;
        lock (_gate)
        {
            teardown = _store.TakeAll();
            failed = _scheduler.FailedCount;
            _scheduler.Clear();
            _reportedMissingShaderBindings.Clear();

            pins = _pins.Count;
            if (pins > 0)
            {
                pinHandles = new List<AssetHandle<IAsset>>(_pins.Values);
                _pins.Clear();
            }
        }

        foreach (var (_, entryBinding, entryOwned) in teardown)
        {
            DestroyQuietly(device, entryBinding, entryOwned);
        }

        if (pinHandles is not null)
        {
            foreach (AssetHandle<IAsset> pin in pinHandles)
                pin.Dispose();
        }

        if (_added.Count > 0)
        {
            while (_added.TryDequeue(out _)) { }
        }
        if (_removed.Count > 0)
        {
            while (_removed.TryDequeue(out _)) { }
        }

        int uploadFailures = Volatile.Read(ref _uploadFailures);
        int destroyFailures = Volatile.Read(ref _destroyFailures);
        int dropped = Volatile.Read(ref _dropped);
        int budgetDeferred = Volatile.Read(ref _budgetDeferred);

        Log.Info(
            $"Render asset binding table disposed: {teardown.Count} binding(s), {pins} render pin(s), "
                + $"{failed} failed upload(s), {uploadFailures} upload failure attempt(s), "
                + $"{destroyFailures} destroy error(s), {dropped} dropped id(s), "
                + $"{budgetDeferred} budget-deferred id(s)."
        );

#if DEBUG
        System.Diagnostics.Debug.Assert(
            _store.BoundCount == 0 && _scheduler.PendingCount == 0 && _pins.Count == 0,
            "RenderAssetBindingTable left state behind after Dispose."
        );
#endif
    }

    private void DrainRetentionReleased(IRenderDevice device)
    {
        while (_source.TryTakeRetentionReleased(out AssetHandle assetHandle))
        {
            // A load may revive the retention before this notification is consumed; the binding is valid then.
            if (_source.IsRetentionHeld(assetHandle))
                continue;

            _scheduler.RemovePending(assetHandle);
            _scheduler.ClearFailed(assetHandle);

            if (
                _store.TryRemoveByAsset(
                    assetHandle,
                    out RenderHandle handle,
                    out IRuntimeBinding binding,
                    out bool owned
                )
            )
            {
                DestroyQuietly(device, binding, owned);
                _removed.Enqueue(handle);
            }

            // The pin kept the record alive until here; dropping it may let the store remove the record.
            DropPin(assetHandle);
        }
    }

    private void DrainRemoved(IRenderDevice device)
    {
        while (_source.TryTakeRemoved(out AssetHandle assetHandle))
        {
            _scheduler.RemovePending(assetHandle);
            _scheduler.ClearFailed(assetHandle);

            // A removed record takes any render-side residue with it.
            if (
                _store.TryRemoveByAsset(
                    assetHandle,
                    out RenderHandle handle,
                    out IRuntimeBinding binding,
                    out bool owned
                )
            )
            {
                DestroyQuietly(device, binding, owned);
                _removed.Enqueue(handle);
            }

            DropPin(assetHandle);
        }
    }

    private void AdoptReady(IRenderDevice device)
    {
        while (_source.TryTakeReady(out AssetHandle assetHandle))
        {
            // A revived record re-announces its id and may retry the upload.
            _scheduler.ClearFailed(assetHandle);

            if (IsBound(assetHandle) || _scheduler.IsPending(assetHandle))
                continue;

            if (!_source.TryAcquirePin(assetHandle, out AssetHandle<IAsset>? pin))
            {
                Interlocked.Increment(ref _dropped);
                continue;
            }

            lock (_gate)
                _pins[assetHandle] = pin;

            _scheduler.AddPending(assetHandle);
        }
    }

    private void UploadPending(IRenderDevice device)
    {
        Volatile.Write(ref _budgetDeferred, _scheduler.UploadPending(device, _uploadHost));
    }

    // Releases one render pin; the record may then become removable by the store.
    private void DropPin(AssetHandle assetHandle)
    {
        AssetHandle<IAsset>? pin = null;
        lock (_gate)
        {
            if (_pins.Remove(assetHandle, out AssetHandle<IAsset>? existing))
                pin = existing;
        }

        pin?.Dispose();
    }

    private void ReportMissingShaderBinding(AssetHandle assetHandle)
    {
        if (assetHandle is null || !assetHandle.IsValid)
            return;

        lock (_gate)
        {
            if (!_reportedMissingShaderBindings.Add(assetHandle))
                return;
        }

        Log.Warning(
            $"Shader asset {assetHandle} has no live binding; mesh draws using it are skipped."
        );
    }

    private void RecordUploadFailure(
        IRenderDevice device,
        AssetHandle assetHandle,
        IAsset asset,
        IAssetUploader uploader
    )
    {
        Interlocked.Increment(ref _uploadFailures);

        string reason = $"{uploader.GetType().Name} could not upload '{asset.GetType().Name}'";
        if (_scheduler.TryMarkFailed(assetHandle, reason))
        {
            Log.Warning($"Asset {assetHandle} upload failed: {reason}; the asset stays unbound.");
        }
    }

    private RenderHandle AddBinding(AssetHandle assetHandle, IRuntimeBinding binding, bool owned)
    {
        RenderHandle handle = _store.Add(assetHandle, binding, owned);
        _added.Enqueue(handle);
        return handle;
    }

    private void DestroyQuietly(IRenderDevice device, IRuntimeBinding binding, bool owned)
    {
        if (!owned)
            return;

        try
        {
            binding.Destroy(device);
        }
        catch (Exception error)
        {
            // A failing destroy must not keep the handle or the render reference alive.
            Interlocked.Increment(ref _destroyFailures);
            Log.Exception(error);
        }
    }

    private void EnsureDevice(IRenderDevice device)
    {
        IRenderDevice? recorded = _device;
        if (recorded is null)
        {
            _device = device;
            return;
        }

        if (!ReferenceEquals(recorded, device))
            throw new InvalidOperationException(
                "RenderAssetBindingTable records the render device on its first call and cannot switch devices."
            );
    }

    private bool IsBound(AssetHandle assetHandle) => _store.IsBound(assetHandle);

    // Adapts the table's bridge, pin and metrics operations to the upload scheduler.
    private sealed class UploadHost : IAssetUploadHost
    {
        private readonly RenderAssetBindingTable _table;

        internal UploadHost(RenderAssetBindingTable table)
        {
            _table = table;
        }

        bool IAssetUploadHost.TryGetView(AssetHandle assetHandle, out AssetView view) =>
            _table._source.TryGetView(assetHandle, out view);

        bool IAssetUploadHost.IsBound(AssetHandle assetHandle) => _table.IsBound(assetHandle);

        void IAssetUploadHost.DropPin(AssetHandle assetHandle) => _table.DropPin(assetHandle);

        void IAssetUploadHost.CountDropped() => Interlocked.Increment(ref _table._dropped);

        void IAssetUploadHost.AddUploadedBinding(AssetHandle assetHandle, IRuntimeBinding binding) =>
            _table.AddBinding(assetHandle, binding, owned: true);

        void IAssetUploadHost.ReportUploadFailure(
            IRenderDevice device,
            AssetHandle assetHandle,
            IAsset asset,
            IAssetUploader uploader
        ) => _table.RecordUploadFailure(device, assetHandle, asset, uploader);
    }
}
