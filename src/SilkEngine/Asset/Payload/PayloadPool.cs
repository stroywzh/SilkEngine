using System.Buffers;

namespace SilkEngine.Asset.Payload;

/// <summary>Pool for decoded texture payload buffers.</summary>
/// <remarks>A dedicated pool is used because the shared pool caps retained arrays at 1 MiB, while textures can be
/// far larger.</remarks>
internal static class PayloadPool
{
    /// <summary>Backing pool for rented pixel buffers.</summary>
    internal static readonly ArrayPool<byte> Bytes = ArrayPool<byte>.Create(1 << 26, 4);

    /// <summary>Rents a buffer of at least <paramref name="length"/> bytes.</summary>
    internal static byte[] Rent(int length) => Bytes.Rent(length);

    /// <summary>Returns a previously rented buffer to the pool.</summary>
    internal static void Return(byte[] buffer) => Bytes.Return(buffer);
}
