using SilkEngine.Rendering;
using SilkEngine.Rendering.Assets;
using SilkEngine.Rendering.BuiltIn;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class UnlitMeshProgramTests
{
    [Fact]
    public void Recording_failure_can_be_closed_and_next_frame_begins()
    {
        var device = new UpdatingDevice();
        var program = UnlitMeshProgram.Create(device);
        try
        {
            var failingCommands = new ThrowingCommandBuffer(recordLimit: 2);
            program.BeginFrame(failingCommands, 1, Float4x4.Identity);
            Assert.Throws<InvalidOperationException>(() =>
                program.RecordDraw(failingCommands, new TestMeshBinding(), Float4x4.Identity, Color.White)
            );
            program.EndFrame();

            var nextFrame = new ThrowingCommandBuffer(recordLimit: int.MaxValue);
            program.BeginFrame(nextFrame, 2, Float4x4.Identity);
            program.EndFrame();

            Assert.True(nextFrame.CommandsCount > 0);
        }
        finally
        {
            program.Dispose();
        }
    }

    private sealed class UpdatingDevice : TestDevice
    {
        public override void UpdateBuffer(
            BufferHandle buffer,
            ReadOnlySpan<byte> data,
            int offsetBytes = 0
        ) { }
    }

    private sealed class ThrowingCommandBuffer(int recordLimit) : ICommandBuffer
    {
        public int CommandsCount { get; private set; }

        public void Record(int commandId, ReadOnlySpan<byte> payload)
        {
            if (CommandsCount >= recordLimit)
                throw new InvalidOperationException("Injected command-buffer failure.");
            CommandsCount++;
        }
    }

    private sealed class TestMeshBinding : IMeshResource
    {
        public BufferHandle VertexBuffer => new(1);
        public BufferHandle IndexBuffer => new(2);
        public int IndexCount => 3;
        public IndexFormat IndexFormat => IndexFormat.UInt16;
        public int VertexStride => 32;
        public void Destroy(IRenderDevice device) { }
    }
}
