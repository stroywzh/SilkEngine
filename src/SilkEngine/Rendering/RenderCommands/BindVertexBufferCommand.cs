using System.Runtime.InteropServices;

using SilkEngine.Rendering.Attributes;

namespace SilkEngine.Rendering;

/// <summary>Binds a vertex buffer together with the interleaved layout of its vertices.</summary>
[RenderCommand((int)RenderCommandKind.BindVertexBuffer, typeof(BindVertexBufferExecutor))]
public readonly struct BindVertexBufferCommand
{
    /// <summary>Vertex buffer to bind.</summary>
    public readonly BufferHandle Buffer;

    /// <summary>Bytes between consecutive vertices; must match <see cref="Layout"/>.</summary>
    public readonly uint Stride;

    /// <summary>Interleaved layout of the vertices.</summary>
    public readonly VertexLayout Layout;

    /// <summary>Creates the command for a two-float position layout.</summary>
    public BindVertexBufferCommand(BufferHandle buffer, uint stride)
        : this(buffer, stride, VertexLayout.Position2) { }

    /// <summary>Creates the command.</summary>
    public BindVertexBufferCommand(BufferHandle buffer, uint stride, VertexLayout layout)
    {
        Buffer = buffer;
        Stride = stride;
        Layout = layout;
    }
}

internal static class BindVertexBufferExecutor
{
    public static void Execute(ReadOnlySpan<byte> param, ref CommandContext ctx)
    {
        var cmd = MemoryMarshal.Read<BindVertexBufferCommand>(param);
        ctx.Device.BindVertexBuffer(cmd.Buffer, cmd.Stride, cmd.Layout);
    }
}
