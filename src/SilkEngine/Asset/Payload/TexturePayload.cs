using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Asset.Payload;

/// <summary>Texture CPU payload: RGBA32 pixels rented from <see cref="PayloadPool"/>.</summary>
/// <remarks>The buffer is valid only while the payload is alive; the payload lives with its asset record and is
/// released when the record is removed. Uploaders must not retain the borrowed view.</remarks>
internal sealed class TexturePayload : IAssetPayload
{
    private readonly byte[] _buffer;
    private readonly int _length;
    private int _returned;

    internal TexturePayload(byte[] buffer, int length)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        _buffer = buffer;
        _length = length;
    }

    /// <summary>RGBA32 pixels; valid only until the payload is consumed.</summary>
    /// <exception cref="ObjectDisposedException">The payload was already returned to the pool.</exception>
    public ReadOnlyMemory<byte> Rgba32 =>
        Volatile.Read(ref _returned) == 0
            ? new ReadOnlyMemory<byte>(_buffer, 0, _length)
            : throw new ObjectDisposedException(nameof(TexturePayload));

    /// <summary>Returns the buffer to the pool exactly once; a second call is a no-op.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _returned, 1) != 0)
            return;

        PayloadPool.Return(_buffer);
    }
}
