using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset;

/// <summary>One-shot ownership of a decoded payload; safe to read and consume from any thread.</summary>
/// <remarks>The lease holds exactly one payload. <see cref="TryBorrow{T}"/> reads it without transferring ownership;
/// <see cref="Consume"/> releases the payload exactly once and clears the lease; <see cref="Dispose"/> is
/// <see cref="Consume"/>. After consumption <see cref="TryBorrow{T}"/> returns <c>false</c>.</remarks>
internal sealed class PayloadLease : IDisposable
{
    private IAssetPayload? _payload;

    private PayloadLease()
    {
        throw new InvalidOperationException();
    }

    internal PayloadLease(IAssetPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        _payload = payload;
    }

    /// <summary>Borrows the payload without transferring ownership.</summary>
    public bool TryBorrow<T>(out T payload)
        where T : class, IAssetPayload
    {
        if (Volatile.Read(ref _payload) is T typed)
        {
            payload = typed;
            return true;
        }

        payload = null!;
        return false;
    }

    /// <summary>Releases the payload if it is still owned; calling this more than once is a no-op.</summary>
    public void Consume() => Interlocked.Exchange(ref _payload, null)?.Dispose();

    /// <summary>Releases the payload if it is still owned; identical to <see cref="Consume"/>.</summary>
    public void Dispose() => Consume();
}
