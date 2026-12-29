using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Internal;

namespace SilkEngine.Asset;

/// <summary>Identity of an asset carried at runtime; an owning handle also keeps that asset alive.</summary>
/// <remarks>Handles compare by the asset they name. A non-owning handle is a value-like reference and disposing
/// it does nothing. An owning ticket releases its reference exactly once; the store's owner thread applies the
/// change at its next commit. Do not touch the asset after its ticket was disposed. Two tickets for the same
/// record are independent and never share their disposed state. The store owns each record's retention; caller
/// tickets come from <see cref="AssetHandle{T}"/>.</remarks>
public abstract class AssetHandle : IDisposable, IEquatable<AssetHandle>
{
    private int _disposed;

    internal AssetHandle(AssetGuid id, AssetLifetime? lifetime, bool retention = false)
    {
        Id = id;
        Lifetime = lifetime;
        Retention = retention;
    }

    /// <summary>The invalid reference, which names no asset.</summary>
    public static AssetHandle Invalid { get; } = new AssetIdentityHandle(AssetGuid.Invalid);

    internal AssetGuid Id { get; }

    internal bool Retention { get; }

    /// <summary>Reference counter this handle contributes to, or <c>null</c> for a non-owning reference.</summary>
    internal AssetLifetime? Lifetime { get; }

    /// <summary>True when the handle names an asset and, for an owning ticket, has not been disposed.</summary>
    public bool IsValid => Id.IsValid && Volatile.Read(ref _disposed) == 0;

    /// <summary>Releases this handle's reference exactly once; non-owning references and repeated calls do nothing.</summary>
    public void Dispose()
    {
        if (Lifetime is null)
            return;

        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        OnReleased();
        ReleaseReference();
    }

    /// <summary>Drops cached asset references in the derived handle while it is being released.</summary>
    protected virtual void OnReleased() { }

    /// <summary>Releases the one reference this handle contributed.</summary>
    protected abstract void ReleaseReference();

    public bool Equals(AssetHandle? other) => other is not null && Id == other.Id;

    public override bool Equals(object? obj) => obj is AssetHandle other && Equals(other);

    public override int GetHashCode() => Id.GetHashCode();

    public static bool operator ==(AssetHandle? left, AssetHandle? right) => Equals(left, right);

    public static bool operator !=(AssetHandle? left, AssetHandle? right) => !Equals(left, right);

    public override string ToString() => Id.ToString();
}

/// <summary>Strongly typed asset reference; an owning ticket also holds one reference while valid.</summary>
/// <remarks>A non-owning reference resolves <see cref="Asset"/> from the current store and does not retain it.
/// Use <see cref="Assets.LoadHandle{T}(string)"/> or <c>Clone</c> when an owning ticket is needed.</remarks>
public sealed class AssetHandle<T> : AssetHandle
    where T : IAsset
{
    private T? _asset;

    internal AssetHandle(AssetGuid guid, T asset, AssetLifetime lifetime)
        : base(guid, lifetime) => _asset = asset;

    internal AssetHandle(AssetGuid id)
        : base(id, lifetime: null) { }

    /// <summary>The invalid reference, which names no asset.</summary>
    public static new AssetHandle<T> Invalid { get; } = new(AssetGuid.Invalid);

    /// <summary>The loaded asset referenced by this handle.</summary>
    /// <exception cref="ObjectDisposedException">The owning ticket was already disposed or the reference is invalid.</exception>
    /// <exception cref="InvalidOperationException">The asset is not currently loaded or the type does not match.</exception>
    public T Asset
    {
        get
        {
            if (!IsValid)
                throw new ObjectDisposedException(nameof(AssetHandle<T>));

            if (_asset is not null)
                return _asset;

            if (AssetSystemHost.TryGet(Id, out T asset))
                return asset;

            throw new InvalidOperationException($"Asset {Id} is not loaded.");
        }
    }

    /// <summary>
    /// Takes one more caller ticket and returns a second, independent handle to the same asset.
    /// <br/> Just simply clone it self.
    /// </summary>
    public static AssetHandle<T> Clone(AssetHandle<T> handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        if (!handle.IsValid)
            throw new ObjectDisposedException(nameof(AssetHandle<T>));

        if (handle.Lifetime is not { } lifetime)
        {
            throw new InvalidOperationException(
                "A non-owning asset reference cannot be cloned; load the asset to obtain a ticket."
            );
        }

        AssetSystemHost.AcquireHandleRef(handle.Id, lifetime);
        return new AssetHandle<T>(handle.Id, handle._asset!, lifetime);
    }

    /// <inheritdoc />
    protected override void OnReleased() => _asset = default!;

    /// <inheritdoc />
    protected override void ReleaseReference() => AssetSystemHost.ReleaseHandle(Id, Lifetime!);
}

/// <summary>Store-owned retention handle: keeps a record alive without publishing the asset.</summary>
/// <remarks>Created by the store and owned by the record itself; only the internal unload and shutdown paths
/// release it.</remarks>
internal sealed class AssetRetentionHandle : AssetHandle
{
    internal AssetRetentionHandle(AssetGuid guid, AssetLifetime lifetime)
        : base(guid, lifetime, true) { }

    /// <inheritdoc />
    protected override void ReleaseReference() => AssetSystemHost.ReleaseRetention(Id, Lifetime!);
}

/// <summary>Non-owning identity reference shared by asset notifications and runtime lookups.</summary>
internal sealed class AssetIdentityHandle : AssetHandle
{
    internal AssetIdentityHandle(AssetGuid id)
        : base(id, lifetime: null) { }

    /// <inheritdoc />
    protected override void ReleaseReference() { }
}

public static class AssetHandleExtension
{
    public static AssetHandle<T> Clone<T>(this AssetHandle<T> handle)
        where T : IAsset
    {
        return AssetHandle<T>.Clone(handle);
    }
}
