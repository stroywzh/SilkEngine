using System.Collections.Concurrent;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Core.AssetSystem.Runtime;
using SilkEngine.Rendering.Abstraction;

namespace SilkEngine.Rendering.Assets;

//TODO: 可优化点：一大堆Lock，我感觉有不少都是不必要的。

/// <summary>Render-thread table of device bindings for loaded assets; owns and releases every binding it creates.</summary>
/// <remarks>Bindings are keyed by asset identity, and each adopted asset keeps an <see cref="AssetHandle{T}"/>
/// render pin alive until its binding is retired; pipelines and scene code only exchange
/// <see cref="RenderHandle"/> values. The uploader set is the render-side set of renderable asset types: a loaded
/// asset of any other type is a data asset and is skipped without a binding. Upload failures are reported through
/// the metrics and, for textures, a shared 1x1 white fallback; only device contract failures escape into the render
/// loop and fail the frame.</remarks>
public sealed class RenderAssetBindingTable : IRenderResourceTable
{
    private const int Rgba32BytesPerPixel = 4;
    private static readonly byte[] WhitePixel = [0xFF, 0xFF, 0xFF, 0xFF];

    // Types the default composition must be able to upload; a missing uploader here is an assembly error.
    private static readonly Type[] BuiltInRenderableTypes = [typeof(Texture), typeof(Mesh)];

    private readonly AssetRenderBridge _source;
    private readonly Dictionary<Type, IAssetUploader> _uploaders = new();
    private readonly object _gate = new();
    private readonly List<BindingSlot> _slots = new();
    private readonly List<int> _freeSlots = new();
    private readonly Dictionary<AssetGuid, RenderHandle> _handles = new();
    private readonly Dictionary<AssetGuid, AssetHandle<IAsset>> _pins = new();
    private readonly ConcurrentQueue<RenderHandle> _added = new();
    private readonly ConcurrentQueue<RenderHandle> _removed = new();
    private readonly List<AssetGuid> _pending = new();
    private readonly Dictionary<AssetGuid, string> _failed = new();

    private IRenderDevice? _device;
    private FallbackTextureBinding? _fallback;
    private bool _disposed;
    private int _boundCount;
    private int _destroyFailures;
    private int _uploadFailures;
    private int _dropped;
    private int _budgetDeferred;

    /// <summary>Creates the render asset binding table over the asset bridge and the built-in uploaders.</summary>
    /// <exception cref="InvalidOperationException">A built-in renderable type has no uploader.</exception>
    /// TODO:这里之后也可以把这个Uploader解耦掉，这里现在是硬编码的
    public RenderAssetBindingTable()
        : this(AssetRenderBridge.Instance, new IAssetUploader[] { new TextureUploader(), new MeshUploader() })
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
        foreach (IAssetUploader uploader in uploaders)
        {
            ArgumentNullException.ThrowIfNull(uploader);

            if (!_uploaders.TryAdd(uploader.AssetType, uploader))
                throw new ArgumentException(
                    $"An uploader for '{uploader.AssetType}' is already registered.",
                    nameof(uploaders)
                );
        }
    }

    // Startup-time assembly check: a missing built-in uploader fails here instead of warning per asset later.
    private void ValidateBuiltInUploaders()
    {
        foreach (Type assetType in BuiltInRenderableTypes)
        {
            if (!_uploaders.ContainsKey(assetType))
                throw new InvalidOperationException(
                    $"No uploader is registered for the built-in renderable type '{assetType.Name}'."
                );
        }
    }

    /// <inheritdoc />
    public int BoundCount
    {
        get
        {
            lock (_gate)
                return _boundCount;
        }
    }

    /// <inheritdoc />
    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _pending.Count;
        }
    }

    /// <inheritdoc />
    public int FailedCount
    {
        get
        {
            lock (_gate)
                return _failed.Count;
        }
    }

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
    public bool IsValid(RenderHandle handle)
    {
        if (!handle.IsValid)
            return false;

        lock (_gate)
            return TryGetSlot(handle, out BindingSlot slot) && slot.Binding is not null;
    }

    /// <inheritdoc />
    public bool TryGetBinding<T>(RenderHandle handle, out T binding)
        where T : class, IRuntimeBinding
    {
        lock (_gate)
        {
            if (TryGetSlot(handle, out BindingSlot slot) && slot.Binding is T typed)
            {
                binding = typed;
                return true;
            }
        }

        binding = null!;
        return false;
    }

    /// <inheritdoc />
    public bool TryTakeAdded(out RenderHandle handle) => _added.TryDequeue(out handle);

    /// <inheritdoc />
    public bool TryTakeRemoved(out RenderHandle handle) => _removed.TryDequeue(out handle);

    /// <inheritdoc />
    public int CollectBindings<T>(List<T> destination)
        where T : class, IRuntimeBinding
    {
        ArgumentNullException.ThrowIfNull(destination);

        int collected = 0;
        lock (_gate)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Binding is T typed)
                {
                    destination.Add(typed);
                    collected++;
                }
            }
        }

        return collected;
    }

    /// <summary>Retires one handle and releases its render pin; the asset is not queued for another upload.</summary>
    /// <returns><c>true</c> when the handle was live; otherwise nothing changes.</returns>
    /// <remarks>Render thread only. The binding is destroyed and textures fall back to the shared white texture.
    /// Recovery is an unload followed by a load (<see cref="Assets.Unload"/> + <see cref="Assets.Load{T}(string)"/>).</remarks>
    public bool Invalidate(RenderHandle handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (
            !TryTakeHandle(handle, out AssetGuid guid, out IRuntimeBinding binding, out bool owned)
        )
            return false;

        DestroyQuietly(_device!, binding, owned);
        _removed.Enqueue(handle);
        DropPin(guid);

        // No retry: record the failure and give textures the fallback; a later Unload + Load recovers the asset.
        TryMarkFailed(guid, "the render side invalidated the binding");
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

        var teardown = new List<(AssetGuid Guid, IRuntimeBinding Binding, bool Owned)>();
        lock (_gate)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                BindingSlot slot = _slots[i];
                if (slot.Binding is not { } binding)
                    continue;

                teardown.Add((slot.Asset, binding, slot.Owned));
                slot.Binding = null;
                slot.Owned = false;
                slot.Asset = AssetGuid.Invalid;
                slot.Generation = NextGeneration(slot.Generation);
                _freeSlots.Add(i);
                _boundCount--;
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

        int pins;
        List<AssetHandle<IAsset>>? pinHandles = null;
        int failed;
        lock (_gate)
        {
            failed = _failed.Count;
            _handles.Clear();
            _pending.Clear();
            _failed.Clear();
            _boundCount = 0;

            pins = _pins.Count;
            if (pins > 0)
            {
                pinHandles = new List<AssetHandle<IAsset>>(_pins.Values);
                _pins.Clear();
            }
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
            _handles.Count == 0 && _pending.Count == 0 && _boundCount == 0 && _pins.Count == 0,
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

            RemovePending(guid);
            ClearFailed(guid);

            if (
                TryRemoveHandle(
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
            RemovePending(guid);
            ClearFailed(guid);

            // A removed record no longer has a binding or a pin; any residue is bookkeeping only.
            DropPin(guid);
        }
    }

    private void AdoptReady(IRenderDevice device)
    {
        while (_source.TryTakeReady(out AssetGuid guid))
        {
            // A revived record re-announces its id: drop a previous fallback and retry the upload.
            if (ClearFailed(guid))
            {
                RetireFallback(device, guid);
            }

            if (IsBound(guid) || IsPending(guid))
                continue;

            if (!_source.TryAcquireHandle(guid, out AssetHandle<IAsset>? pin))
            {
                Interlocked.Increment(ref _dropped);
                continue;
            }

            lock (_gate)
                _pins[guid] = pin;

            AddPending(guid);
        }
    }

    private void UploadPending(IRenderDevice device)
    {
        int maxAttempts = Application.AssetSetting.MaxUploadsPerFrame;
        long maxBytes = Application.AssetSetting.MaxUploadBytesPerFrame;
        int attempts = 0;
        long bytes = 0;
        int deferred = 0;

        int index = 0;
        while (index < _pending.Count)
        {
            if (maxAttempts > 0 && attempts >= maxAttempts)
            {
                deferred = _pending.Count - index;
                break;
            }

            AssetGuid guid = _pending[index];

            if (!_source.TryGetView(guid, out AssetView view))
            {
                // The record left the store between the ready notification and this attempt.
                Interlocked.Increment(ref _dropped);
                DropPin(guid);
                RemovePendingAt(index);
                continue;
            }

            IAsset asset = view.Asset;

            if (IsBound(guid))
            {
                RemovePendingAt(index);
                continue;
            }

            if (!_uploaders.TryGetValue(asset.GetType(), out IAssetUploader? uploader))
            {
                // A data asset (for example a Scene) has no render representation; skipping it is normal.
                DropPin(guid);
                RemovePendingAt(index);
                continue;
            }

            long estimate = EstimateUploadBytes(asset);
            if (maxBytes > 0 && bytes + estimate > maxBytes && bytes > 0)
            {
                deferred = _pending.Count - index;
                break;
            }

            attempts++;
            bytes += estimate;

            IRuntimeBinding binding;
            AssetUploadResult result;
            var context = new AssetUploadContext(view, device);
            try
            {
                result = uploader.TryUpload(in context, out binding);
            }
            catch
            {
                // Device and contract failures fail the frame instead of turning into a silent fallback.
                DropPin(guid);
                RemovePendingAt(index);
                throw;
            }
            finally
            {
                // The payload is one-shot: decoded pixels are only valid inside the upload call.
                view.Payload.Consume();
            }

            if (result == AssetUploadResult.Uploaded && binding is not null)
            {
                AddBinding(guid, binding, owned: true);
                RemovePendingAt(index);
                continue;
            }

            DropPin(guid);
            RecordUploadFailure(device, guid, asset, uploader);
            RemovePendingAt(index);
        }

        Volatile.Write(ref _budgetDeferred, deferred);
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
        if (TryMarkFailed(assetId, reason))
        {
            Log.Warning(
                asset is Texture
                    ? $"Asset {assetId.Value} upload failed: {reason}; drawing the fallback texture instead."
                    : $"Asset {assetId.Value} upload failed: {reason}; the asset stays unbound."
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
            !TryRemoveHandle(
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
        RenderHandle handle;
        lock (_gate)
        {
            int index;
            if (_freeSlots.Count > 0)
            {
                index = _freeSlots[^1];
                _freeSlots.RemoveAt(_freeSlots.Count - 1);
            }
            else
            {
                index = _slots.Count;
                _slots.Add(new BindingSlot());
            }

            BindingSlot slot = _slots[index];
            slot.Generation = NextGeneration(slot.Generation);
            slot.Binding = binding;
            slot.Owned = owned;
            slot.Asset = assetId;

            handle = new RenderHandle((uint)index, slot.Generation);
            _handles[assetId] = handle;
            _boundCount++;
        }

        _added.Enqueue(handle);
        return handle;
    }

    private bool TryRemoveHandle(
        AssetGuid assetId,
        out RenderHandle handle,
        out IRuntimeBinding binding,
        out bool owned
    )
    {
        lock (_gate)
        {
            if (!_handles.Remove(assetId, out handle) || !TryGetSlot(handle, out BindingSlot slot))
            {
                binding = null!;
                owned = false;
                return false;
            }

            binding = slot.Binding!;
            owned = slot.Owned;
            RetireSlot(handle.Slot, slot);
            return true;
        }
    }

    private bool TryTakeHandle(
        RenderHandle handle,
        out AssetGuid assetId,
        out IRuntimeBinding binding,
        out bool owned
    )
    {
        lock (_gate)
        {
            if (!TryGetSlot(handle, out BindingSlot slot))
            {
                assetId = AssetGuid.Invalid;
                binding = null!;
                owned = false;
                return false;
            }

            assetId = slot.Asset;
            binding = slot.Binding!;
            owned = slot.Owned;
            _handles.Remove(assetId);
            RetireSlot(handle.Slot, slot);
            return true;
        }
    }

    private void RetireSlot(uint index, BindingSlot slot)
    {
        slot.Binding = null;
        slot.Owned = false;
        slot.Asset = AssetGuid.Invalid;
        slot.Generation = NextGeneration(slot.Generation);
        _freeSlots.Add((int)index);
        _boundCount--;
    }

    private bool TryGetSlot(RenderHandle handle, out BindingSlot slot)
    {
        slot = null!;
        if (!handle.IsValid)
            return false;

        int index = (int)handle.Slot;
        if (index < 0 || index >= _slots.Count)
            return false;

        BindingSlot candidate = _slots[index];
        if (candidate.Generation != handle.Generation || candidate.Binding is null)
            return false;

        slot = candidate;
        return true;
    }

    private static uint NextGeneration(uint generation) =>
        generation == uint.MaxValue ? 1u : generation + 1u;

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

    /// 这里用于估计上传的byte数量，后续增加内容的时候直接改switch就行，这里必须是hardcode来处理各种实际情况
    private static long EstimateUploadBytes(IAsset asset) =>
        asset switch
        {
            Texture texture => (long)texture.Width * texture.Height * Rgba32BytesPerPixel,
            Mesh mesh =>
                (long)mesh.VertexCount * mesh.VertexStride
                + (long)mesh.IndexCount * (mesh.IndexFormat == IndexFormat.UInt16 ? 2 : 4),
            _ => 0L,
        };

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

    private bool IsBound(AssetGuid assetId)
    {
        lock (_gate)
            return _handles.ContainsKey(assetId);
    }

    private bool IsPending(AssetGuid assetId) => _pending.Contains(assetId);

    private void AddPending(AssetGuid assetId)
    {
        lock (_gate)
        {
            if (!_pending.Contains(assetId))
                _pending.Add(assetId);
        }
    }

    private void RemovePending(AssetGuid assetId)
    {
        lock (_gate)
            _pending.Remove(assetId);
    }

    private void RemovePendingAt(int index)
    {
        lock (_gate)
            _pending.RemoveAt(index);
    }

    private bool TryMarkFailed(AssetGuid assetId, string reason)
    {
        lock (_gate)
            return _failed.TryAdd(assetId, reason);
    }

    private bool ClearFailed(AssetGuid assetId)
    {
        lock (_gate)
            return _failed.Remove(assetId);
    }

    private sealed class BindingSlot
    {
        internal uint Generation;
        internal IRuntimeBinding? Binding;
        internal bool Owned;
        internal AssetGuid Asset;
    }
}
