using SilkEngine.Asset.Abstractions;
using SilkEngine.Core.AssetSystem.Runtime;

namespace SilkEngine.Asset;

/// <summary>Ownership ticket for one loaded asset: its identity plus exactly one reference.</summary>
/// <remarks>Dispose releases the reference exactly once and may be called from any thread; the store's owner
/// thread applies the change at its next commit. Do not touch the asset after its ticket was disposed.
/// Two tickets for the same record are independent and never share their disposed state. The store owns each
/// record's retention; the asset only reads its identity and lifetime from it. Caller tickets come from
/// <see cref="AssetHandle{T}"/> and are released by the caller; a plain load creates no ticket.
/// <see cref="AssetRetentionHandle"/> never escapes the engine.</remarks>
public abstract class AssetHandle : IDisposable
{
    private int _disposed;

    private bool _retention;

    internal AssetHandle(AssetGuid guid, AssetLifetime lifetime, bool retention = false)
    {
        Guid = guid;
        Lifetime = lifetime;
        _disposed = 0;
        _retention = retention;
    }

    /// <summary>Identity of the asset this handle keeps alive.</summary>
    public AssetGuid Guid { get; }

    internal bool Retention => _retention;

    /// <summary>Reference counter this handle contributes to; owned by the asset record.</summary>
    internal AssetLifetime Lifetime { get; }

    /// <summary>True until <see cref="Dispose"/> released the reference.</summary>
    public bool IsValid => Volatile.Read(ref _disposed) == 0;

    /// <summary>Releases this handle's reference exactly once; a second call is a no-op.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        OnReleased();
        ReleaseReference();
    }

    /// <summary>Drops cached asset references in the derived handle while it is being released.</summary>
    protected virtual void OnReleased() { }

    /// <summary>Releases the one reference this handle contributed.</summary>
    protected abstract void ReleaseReference();
}

/// <summary>Strongly typed caller ticket for <typeparamref name="T"/>; holds one reference while valid.</summary>
public sealed class AssetHandle<T> : AssetHandle
    where T : IAsset
{
    private T _asset;

    internal AssetHandle(AssetGuid guid, T asset, AssetLifetime lifetime)
        : base(guid, lifetime) => _asset = asset;

    /// <summary>The loaded asset.</summary>
    /// <exception cref="ObjectDisposedException">The handle was already disposed.</exception>
    /// <exception cref="InvalidOperationException">The record no longer publishes this asset.</exception>
    public T Asset
    {
        get
        {
            if (!IsValid)
                throw new ObjectDisposedException(nameof(AssetHandle<T>));

            return _asset
                ?? throw new InvalidOperationException($"Asset {Guid} is no longer available.");
        }
    }

    /// <summary>
    /// Takes one more caller ticket and returns a second, independent handle to the same asset.
    /// <br/> Just simply clone it self.
    /// </summary>
    public static AssetHandle<T> Clone(AssetHandle<T> handle)
    {
        if (!handle.IsValid)
            throw new ObjectDisposedException(nameof(AssetHandle<T>));

        AssetSystemHost.AcquireHandleRef(handle.Guid, handle.Lifetime);
        return new AssetHandle<T>(handle.Guid, handle._asset, handle.Lifetime);
    }

    /// <inheritdoc />
    protected override void OnReleased() => _asset = default!;

    /// <inheritdoc />
    protected override void ReleaseReference() => AssetSystemHost.ReleaseHandle(Guid, Lifetime);
}

/// <summary>Store-owned retention handle: keeps a record alive without publishing the asset.</summary>
/// <remarks>Created by the store and owned by the record itself; only the internal unload and shutdown paths
/// release it.</remarks>
internal sealed class AssetRetentionHandle : AssetHandle
{
    internal AssetRetentionHandle(AssetGuid guid, AssetLifetime lifetime)
        : base(guid, lifetime, true) { }

    /// <inheritdoc />
    protected override void ReleaseReference() => AssetSystemHost.ReleaseRetention(Guid, Lifetime);
}

public static class AssetHandleExtension
{
    public static AssetHandle<T> Clone<T>(this AssetHandle<T> handle)
        where T : IAsset
    {
        return AssetHandle<T>.Clone(handle);
    }
}
