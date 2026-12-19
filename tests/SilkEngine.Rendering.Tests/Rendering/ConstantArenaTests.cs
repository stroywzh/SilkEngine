using System.Runtime.InteropServices;
using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class ConstantArenaTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DrawBlock
    {
        public long A;
        public long B;
        public long C;
        public long D;
        public long E;
        public long F;
        public long G;
        public long H;
        public long I;
        public long J;
    }

    [Fact]
    public void Frame_grows_into_another_chunk_and_uploads_every_used_chunk()
    {
        var device = new RecordingDevice();
        var arena = new ConstantArena(device);
        try
        {
            arena.BeginFrame(1);
            BufferHandle firstBuffer = default;
            for (int i = 0; i < 300; i++)
            {
                ConstantRange range = arena.Write(new DrawBlock { A = i });
                if (i == 0)
                    firstBuffer = range.Buffer;
                else if (i == 0 || range.Buffer == firstBuffer)
                    Assert.True(i < 256, "A range past the first chunk must use a second buffer.");
            }

            arena.Upload();

            Assert.Equal(2, device.CreatedBuffers.Count);
            Assert.Equal(2, device.Uploads.Count);
            Assert.Equal(2, device.CreatedBuffers.Distinct().Count());
        }
        finally
        {
            arena.Dispose();
        }

        Assert.Equal(2, device.DestroyedBuffers.Count);
    }

    [Fact]
    public void BeginFrame_resets_chunk_position_without_allocating_again()
    {
        var device = new RecordingDevice();
        var arena = new ConstantArena(device);
        try
        {
            arena.BeginFrame(1);
            for (int i = 0; i < 300; i++)
                arena.Write(new DrawBlock());
            arena.Upload();
            int allocated = device.CreatedBuffers.Count;

            arena.BeginFrame(4);
            arena.Write(new DrawBlock());
            arena.Upload();

            Assert.Equal(allocated, device.CreatedBuffers.Count);
            Assert.Equal(3, device.Uploads.Count);
        }
        finally
        {
            arena.Dispose();
        }
    }

    private sealed class RecordingDevice : TestDevice
    {
        internal List<BufferHandle> CreatedBuffers { get; } = new();
        internal List<BufferHandle> DestroyedBuffers { get; } = new();
        internal List<(BufferHandle Buffer, int Bytes)> Uploads { get; } = new();

        public override BufferHandle CreateBuffer(in BufferDesc desc)
        {
            BufferHandle buffer = base.CreateBuffer(in desc);
            CreatedBuffers.Add(buffer);
            return buffer;
        }

        public override void UpdateBuffer(
            BufferHandle buffer,
            ReadOnlySpan<byte> data,
            int offsetBytes = 0
        ) => Uploads.Add((buffer, data.Length));

        public override void DestroyBuffer(BufferHandle buffer) =>
            DestroyedBuffers.Add(buffer);
    }
}
