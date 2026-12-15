using System.Collections.Concurrent;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Internal;


namespace SilkEngine.Rendering.Assets;

/// <summary>Render-thread table of device bindings for loaded assets; owns and releases every binding it creates.</summary>
/// <remarks>Bindings are keyed by asset identity, and each adopted asset keeps an <see cref="AssetHandle{T}"/>
/// render pin alive until its binding is retired; pipelines and scene code only exchange
/// <see cref="RenderHandle"/> values. The uploader set is the render-side set of renderable asset types: a loaded
/// asset of any other type is a data asset and is skipped without a binding. Upload failures are reported through
/// the metrics and, for textures, a shared 1x1 white fallback; a shader whose compilation fails stays unbound and
/// its materials fall back to the built-in shader. Only device contract failures escape into the render loop and fail
/// the frame.</remarks>
public sealed class RenderAssetBindingTable : IRenderResourceTable
{
    private static readonly byte[] WhitePixel = [0xFF, 0xFF, 0xFF, 0xFF];

    // Types the default composition must be able to upload; a missing uploader here is an assembly error.
    private static readonly Type[] BuiltInRenderableTypes =
        [typeof(Texture), typeof(Mesh), typeof(Shader)];

    private readonly AssetRenderBridge _source;
    private readonly object _gate = new();
    private readonly RenderBindingStore _store;
    private readonly AssetUploadScheduler _scheduler;
    private readonly IAssetUploadHost _uploadHost;
    private readonly Dictionary<AssetGuid, AssetHandle<IAsset>> _pins = new();
    private readonly ConcurrentQueue<RenderHandle> _added = new();
    private readonly ConcurrentQueue<RenderHandle> _removed = new();

    private IRenderDevice? _device;
    private FallbackTextureBinding? _fallback;
    private bool _disposed;
    private int _destroyFailures;
    private int _uploadFailures;
    private int _dropped;
    private int _budgetDeferred;

    /// <summary>Creates the render asset binding table over the asset bridge and the built-in uploaders.</summary>
    /// <exception cref="InvalidOperationException">A built-in renderable type has no uploader.</exception>
    /// TODO:这里之后也可以把这个Uploader解耦掉，这里现在是硬编码的
    public RenderAssetBindingTable()
        : this(
            AssetRenderBridge.Instance,
            new IAssetUploader[] { new TextureUploader(), new MeshUploader(), new ShaderUploader() }
        )
    {
        ValidateBuiltInUploaders();
    }

    /// <summary>Creates a table over an explicit bridge and uploader set; tests and custom compositions only.</summary>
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

    // Startup-time assembly check: a missing built-in uploader fails here instead of warning per asset later.
    private void ValidateBuiltInUploaders()
    {
        foreach (Type assetType in BuiltInRenderableTypes)
        {
            if (!_scheduler.HasUploader(assetType))
                throw new InvalidOperationException(
                    $"No uploader is registered for the built-in renderable type '{assetType.Name}'."
                );
        }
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
        DrainRemoved();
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
    public bool TryGetBinding<T>(AssetGuid assetId, out T binding)
        where T : class, IRuntimeBinding => _store.TryGetBinding(assetId, out binding);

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
                out AssetGuid guid,
                out IRuntimeBinding binding,
                out bool owned
            )
        )
            return false;

        DestroyQuietly(_device!, binding, owned);
        _removed.Enqueue(handle);
        DropPin(guid);

        // No retry: record the failure and give textures the fallback; a later Unload + Load recovers the asset.
        _scheduler.TryMarkFailed(guid, "the render side invalidated the binding");
        if (
            _source.TryGetView(guid, out AssetView view)
            && view.Asset is Texture
            && !IsBound(guid)
        )
            AddBinding(guid, EnsureFallback(_device!), owned: false);

        return true;
    }

    /// <summary>Destroys every binding and the shared fallback texture, then clears the table; later calls do nothing.</summary>
    /// <remarks>Render thread only. A destroy failure is logged and skipped so the remaining bindings still release.
    /// A destroy failure never keeps a handle alive. Render pins are disposed after every binding is gone.</remarks>
    public void Dispose(IRenderDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (_disposed)
            return;

        EnsureDevice(device);
        _disposed = true;

        List<(AssetGuid Guid, IRuntimeBinding Binding, bool Owned)> teardown;
        int pins;
        List<AssetHandle<IAsset>>? pinHandles = null;
        int failed;
        lock (_gate)
        {
            teardown = _store.TakeAll();
            failed = _scheduler.FailedCount;
            _scheduler.Clear();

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

        FallbackTextureBinding? fallback = _fallback;
        _fallback = null;
        if (fallback is not null)
            DestroyQuietly(device, fallback, owned: true);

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
        while (_source.TryTakeRetentionReleased(out AssetGuid guid))
        {
            // A load may revive the retention before this notification is consumed; the binding is valid then.
            if (_source.IsRetentionHeld(guid))
                continue;

            _scheduler.RemovePending(guid);
            _scheduler.ClearFailed(guid);

            if (
                _store.TryRemoveByAsset(
                    guid,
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
            DropPin(guid);
        }
    }

    private void DrainRemoved()
    {
        while (_source.TryTakeRemoved(out AssetGuid guid))
        {
            _scheduler.RemovePending(guid);
            _scheduler.ClearFailed(guid);

            // A removed record no longer has a binding or a pin; any residue is bookkeeping only.
            DropPin(guid);
        }
    }

    private void AdoptReady(IRenderDevice device)
    {
        while (_source.TryTakeReady(out AssetGuid guid))
        {
            // A revived record re-announces its id: drop a previous fallback and retry the upload.
            if (_scheduler.ClearFailed(guid))
            {
                RetireFallback(device, guid);
            }

            if (IsBound(guid) || _scheduler.IsPending(guid))
                continue;

            if (!_source.TryAcquireHandle(guid, out AssetHandle<IAsset>? pin))
            {
                Interlocked.Increment(ref _dropped);
                continue;
            }

            lock (_gate)
                _pins[guid] = pin;

            _scheduler.AddPending(guid);
        }
    }

    private void UploadPending(IRenderDevice device)
    {
        Volatile.Write(ref _budgetDeferred, _scheduler.UploadPending(device, _uploadHost));
    }

    // Releases one render pin; the record may then become removable by the store.
    private void DropPin(AssetGuid guid)
    {
        AssetHandle<IAsset>? pin = null;
        lock (_gate)
        {
            if (_pins.Remove(guid, out AssetHandle<IAsset>? existing))
                pin = existing;
        }

        pin?.Dispose();
    }

    private void RecordUploadFailure(
        IRenderDevice device,
        AssetGuid assetId,
        IAsset asset,
        IAssetUploader uploader
    )
    {
        Interlocked.Increment(ref _uploadFailures);

        string reason = $"{uploader.GetType().Name} could not upload '{asset.GetType().Name}'";
        if (_scheduler.TryMarkFailed(assetId, reason))
        {
            Log.Warning(
                asset switch
                {
                    Texture =>
                        $"Asset {assetId.Value} upload failed: {reason}; drawing the fallback texture instead.",
                    Shader =>
                        $"Asset {assetId.Value} upload failed: {reason}; materials using it fall back to the built-in shader.",
                    _ => $"Asset {assetId.Value} upload failed: {reason}; the asset stays unbound.",
                }
            );
        }

        // Only textures have a fallback today; other asset types simply stay unbound.
        if (asset is not Texture || IsBound(assetId))
            return;

        AddBinding(assetId, EnsureFallback(device), owned: false);
    }

    private ITextureBinding EnsureFallback(IRenderDevice device)
    {
        FallbackTextureBinding? fallback = _fallback;
        if (fallback is not null)
            return fallback;

        TextureHandle handle = device.CreateTexture(
            new TextureDesc(1, 1, TextureFormat.RGBA32, TextureColorSpace.SRGB, 1, WhitePixel)
        );

        fallback = new FallbackTextureBinding(handle);
        _fallback = fallback;
        return fallback;
    }

    private void RetireFallback(IRenderDevice device, AssetGuid assetId)
    {
        if (
            !_store.TryRemoveByAsset(
                assetId,
                out RenderHandle handle,
                out IRuntimeBinding binding,
                out bool owned
            )
        )
            return;

        DestroyQuietly(device, binding, owned);
        _removed.Enqueue(handle);
    }

    private RenderHandle AddBinding(AssetGuid assetId, IRuntimeBinding binding, bool owned)
    {
        RenderHandle handle = _store.Add(assetId, binding, owned);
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

    private bool IsBound(AssetGuid assetId) => _store.IsBound(assetId);

    // Adapts the table's bridge, pin, fallback and metrics operations to the upload scheduler.
    private sealed class UploadHost : IAssetUploadHost
    {
        private readonly RenderAssetBindingTable _table;

        internal UploadHost(RenderAssetBindingTable table)
        {
            _table = table;
        }

        bool IAssetUploadHost.TryGetView(AssetGuid assetId, out AssetView view) =>
            _table._source.TryGetView(assetId, out view);

        bool IAssetUploadHost.IsBound(AssetGuid assetId) => _table.IsBound(assetId);

        void IAssetUploadHost.DropPin(AssetGuid assetId) => _table.DropPin(assetId);

        void IAssetUploadHost.CountDropped() => Interlocked.Increment(ref _table._dropped);

        void IAssetUploadHost.AddUploadedBinding(AssetGuid assetId, IRuntimeBinding binding) =>
            _table.AddBinding(assetId, binding, owned: true);

        void IAssetUploadHost.ReportUploadFailure(
            IRenderDevice device,
            AssetGuid assetId,
            IAsset asset,
            IAssetUploader uploader
        ) => _table.RecordUploadFailure(device, assetId, asset, uploader);
    }
}
