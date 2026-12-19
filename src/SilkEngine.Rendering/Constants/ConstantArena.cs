using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;


namespace SilkEngine.Rendering;

/// <summary>A byte range inside one uniform buffer owned by a <see cref="ConstantArena"/>.</summary>
internal readonly record struct ConstantRange(BufferHandle Buffer, uint OffsetBytes);

// Render-thread only. Three rotating frame slices; a slice grows by whole uniform-buffer chunks
// when a frame needs more than one chunk. A slice must not be rewritten while an in-flight
// frame still references it.
internal sealed class ConstantArena
{
    internal const int SliceCount = 3;
    internal const int SliceSizeBytes = 64 * 1024;
    internal const int Alignment = 256;

    private readonly IRenderDevice _device;
    private readonly List<Chunk>[] _slices = [new(), new(), new()];
    private int _sliceIndex;
    private int _chunkIndex;
    private int _usedBytes;

    internal ConstantArena(IRenderDevice device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
    }

    internal void BeginFrame(ulong frameIndex)
    {
        _sliceIndex = (int)(frameIndex % SliceCount);
        _chunkIndex = 0;
        _usedBytes = 0;
    }

    internal ConstantRange Write<T>(in T value)
        where T : unmanaged
    {
        int size = Unsafe.SizeOf<T>();
        int offsetInSlice = (_usedBytes + Alignment - 1) / Alignment * Alignment;
        if (offsetInSlice + size > SliceSizeBytes)
        {
            _chunkIndex++;
            _usedBytes = 0;
            offsetInSlice = 0;
        }

        Chunk chunk = EnsureChunk(_chunkIndex);
        MemoryMarshal.Write(chunk.Staging.AsSpan(offsetInSlice, size), in value);
        _usedBytes = offsetInSlice + size;
        return new ConstantRange(chunk.Buffer, (uint)offsetInSlice);
    }

    internal void Upload()
    {
        if (_chunkIndex == 0 && _usedBytes == 0)
            return;

        List<Chunk> chunks = _slices[_sliceIndex];
        for (int i = 0; i < _chunkIndex; i++)
            _device.UpdateBuffer(chunks[i].Buffer, chunks[i].Staging);
        if (_usedBytes > 0)
            _device.UpdateBuffer(chunks[_chunkIndex].Buffer, chunks[_chunkIndex].Staging.AsSpan(0, _usedBytes));
    }

    internal void Dispose()
    {
        foreach (List<Chunk> chunks in _slices)
        {
            foreach (Chunk chunk in chunks)
                _device.DestroyBuffer(chunk.Buffer);
            chunks.Clear();
        }
    }

    private Chunk EnsureChunk(int index)
    {
        List<Chunk> chunks = _slices[_sliceIndex];
        while (chunks.Count <= index)
        {
            var staging = new byte[SliceSizeBytes];
            BufferHandle buffer = _device.CreateBuffer(
                new BufferDesc(SliceSizeBytes, BufferUsage.Uniform)
            );
            chunks.Add(new Chunk(buffer, staging));
        }
        return chunks[index];
    }

    private sealed class Chunk(BufferHandle buffer, byte[] staging)
    {
        internal BufferHandle Buffer { get; } = buffer;
        internal byte[] Staging { get; } = staging;
    }
}
