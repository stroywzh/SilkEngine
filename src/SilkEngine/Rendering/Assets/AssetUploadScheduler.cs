using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;


namespace SilkEngine.Rendering.Assets;

/// <summary>Pending ids, uploader set and per-frame upload budget for the render binding table.</summary>
/// <remarks>
/// Pending and failed state is guarded by the gate shared with the owning table. The upload loop runs on the render
/// thread and calls back into the table for bridge, pin, binding and fallback side effects without holding the gate
/// across uploader calls.
/// </remarks>
internal sealed class AssetUploadScheduler
{
    private const int Rgba32BytesPerPixel = 4;

    private readonly object _gate;
    private readonly Dictionary<Type, IAssetUploader> _uploaders = new();
    private readonly List<AssetHandle> _pending = new();
    private readonly Dictionary<AssetHandle, string> _failed = new();

    internal AssetUploadScheduler(object gate, IEnumerable<IAssetUploader> uploaders)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(uploaders);

        _gate = gate;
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

    /// <summary>Number of assets waiting for an upload attempt.</summary>
    internal int PendingCount
    {
        get
        {
            lock (_gate)
                return _pending.Count;
        }
    }

    /// <summary>Number of assets whose last upload attempt failed.</summary>
    internal int FailedCount
    {
        get
        {
            lock (_gate)
                return _failed.Count;
        }
    }

    /// <summary>True when an uploader is registered for the exact <paramref name="assetType"/>.</summary>
    internal bool HasUploader(Type assetType)
    {
        lock (_gate)
            return _uploaders.ContainsKey(assetType);
    }

    /// <summary>True when <paramref name="assetHandle"/> is already queued for upload.</summary>
    internal bool IsPending(AssetHandle assetHandle)
    {
        lock (_gate)
            return _pending.Contains(assetHandle);
    }

    /// <summary>Queues <paramref name="assetHandle"/> once for a future upload attempt.</summary>
    internal void AddPending(AssetHandle assetHandle)
    {
        lock (_gate)
        {
            if (!_pending.Contains(assetHandle))
                _pending.Add(assetHandle);
        }
    }

    /// <summary>Removes <paramref name="assetHandle"/> from the pending queue, if present.</summary>
    internal void RemovePending(AssetHandle assetHandle)
    {
        lock (_gate)
            _pending.Remove(assetHandle);
    }

    /// <summary>Removes the pending entry at <paramref name="index"/>; render thread only.</summary>
    internal void RemovePendingAt(int index)
    {
        lock (_gate)
            _pending.RemoveAt(index);
    }

    /// <summary>Marks <paramref name="assetHandle"/> failed once; false when it was already marked.</summary>
    internal bool TryMarkFailed(AssetHandle assetHandle, string reason)
    {
        lock (_gate)
            return _failed.TryAdd(assetHandle, reason);
    }

    /// <summary>Clears the failed mark for <paramref name="assetHandle"/>; true when one was present.</summary>
    internal bool ClearFailed(AssetHandle assetHandle)
    {
        lock (_gate)
            return _failed.Remove(assetHandle);
    }

    /// <summary>Clears pending and failed state for teardown and returns how many assets were marked failed.</summary>
    internal int Clear()
    {
        lock (_gate)
        {
            int failed = _failed.Count;
            _pending.Clear();
            _failed.Clear();
            return failed;
        }
    }

    /// <summary>Uploads pending assets within the per-frame attempt and byte budgets; returns the deferred count.</summary>
    internal int UploadPending(IRenderDevice device, IAssetUploadHost host)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(host);

        int maxAttempts = Application.AssetSetting.MaxUploadsPerFrame;
        long maxBytes = Application.AssetSetting.MaxUploadBytesPerFrame;
        int attempts = 0;
        long bytes = 0;
        int deferred = 0;
        Dictionary<Type, int>? typeAttempts = null;

        int index = 0;
        while (index < _pending.Count)
        {
            if (maxAttempts > 0 && attempts >= maxAttempts)
            {
                deferred += _pending.Count - index;
                break;
            }

            AssetHandle handle = _pending[index];

            if (!host.TryGetView(handle, out AssetView view))
            {
                // The record left the store between the ready notification and this attempt.
                host.CountDropped();
                host.DropPin(handle);
                RemovePendingAt(index);
                continue;
            }

            IAsset asset = view.Asset;

            if (host.IsBound(handle))
            {
                RemovePendingAt(index);
                continue;
            }

            if (!_uploaders.TryGetValue(asset.GetType(), out IAssetUploader? uploader))
            {
                // A data asset (for example a SceneAsset) has no render representation; skipping it is normal.
                host.DropPin(handle);
                RemovePendingAt(index);
                continue;
            }

            long estimate = EstimateUploadBytes(asset);
            if (maxBytes > 0 && bytes + estimate > maxBytes && bytes > 0)
            {
                deferred += _pending.Count - index;
                break;
            }

            // A per-type budget (for example shader compilation) defers the asset with its payload untouched;
            // later assets of other types still upload in this frame and the deferred one retries next frame.
            int typeBudget = uploader.UploadsPerFrame;
            if (typeBudget > 0)
            {
                typeAttempts ??= new Dictionary<Type, int>();
                typeAttempts.TryGetValue(asset.GetType(), out int typeUsed);
                if (typeUsed >= typeBudget)
                {
                    deferred++;
                    index++;
                    continue;
                }

                typeAttempts[asset.GetType()] = typeUsed + 1;
            }

            attempts++;
            bytes += estimate;

            IRuntimeBinding binding;
            AssetUploadResult result;
            var context = new AssetUploadContext(view, device);
            // A throwing uploader keeps its pending entry and render pin: the frame fails, and the
            // same attempt is retried on the next frame without re-acquiring the record.
            result = uploader.TryUpload(in context, out binding);

            if (result == AssetUploadResult.Uploaded && binding is not null)
            {
                host.AddUploadedBinding(handle, binding);
                RemovePendingAt(index);
                continue;
            }
            if (result == AssetUploadResult.Skipped)
            {
                host.DropPin(handle);
                RemovePendingAt(index);
                continue;
            }

            host.DropPin(handle);
            host.ReportUploadFailure(device, handle, asset, uploader);
            RemovePendingAt(index);
        }

        return deferred;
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
}
