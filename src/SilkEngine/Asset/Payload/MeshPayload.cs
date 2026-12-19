using SilkEngine.Asset.Abstractions;
using SilkEngine.Rendering;

namespace SilkEngine.Asset.Payload;

/// <summary>Mesh CPU payload: interleaved vertex bytes followed by index bytes, rented from <see cref="PayloadPool"/>.</summary>
/// <remarks>The buffer is valid only while the payload is alive; the payload lives with its asset record and is
/// released when the record is removed. Uploaders must not retain the borrowed view.</remarks>
internal sealed class MeshPayload : IAssetPayload
{
    private readonly byte[] _buffer;
    private readonly int _vertexLength;
    private readonly int _indexLength;
    private int _returned;

    internal MeshPayload(
        byte[] buffer,
        int vertexLength,
        int indexLength,
        int vertexCount,
        int indexCount,
        int vertexStride,
        IndexFormat indexFormat
    )
    {
        ArgumentNullException.ThrowIfNull(buffer);
        _buffer = buffer;
        _vertexLength = vertexLength;
        _indexLength = indexLength;
        VertexCount = vertexCount;
        IndexCount = indexCount;
        VertexStride = vertexStride;
        IndexFormat = indexFormat;
    }

    /// <summary>Number of vertices in the vertex slice.</summary>
    public int VertexCount { get; }

    /// <summary>Number of indices in the index slice.</summary>
    public int IndexCount { get; }

    /// <summary>Bytes per vertex.</summary>
    public int VertexStride { get; }

    /// <summary>Element format of the index slice.</summary>
    public IndexFormat IndexFormat { get; }

    /// <summary>Interleaved vertex bytes; valid only until the payload is consumed.</summary>
    /// <exception cref="ObjectDisposedException">The payload was already returned to the pool.</exception>
    public ReadOnlyMemory<byte> Vertices =>
        Volatile.Read(ref _returned) == 0
            ? new ReadOnlyMemory<byte>(_buffer, 0, _vertexLength)
            : throw new ObjectDisposedException(nameof(MeshPayload));

    /// <summary>Index bytes; valid only until the payload is consumed.</summary>
    /// <exception cref="ObjectDisposedException">The payload was already returned to the pool.</exception>
    public ReadOnlyMemory<byte> Indices =>
        Volatile.Read(ref _returned) == 0
            ? new ReadOnlyMemory<byte>(_buffer, _vertexLength, _indexLength)
            : throw new ObjectDisposedException(nameof(MeshPayload));

    /// <summary>Returns the buffer to the pool exactly once; a second call is a no-op.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _returned, 1) != 0)
            return;

        PayloadPool.Return(_buffer);
    }
}
