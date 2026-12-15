using System.Runtime.InteropServices;
using SilkEngine.Rendering.Attributes;

namespace SilkEngine.Rendering;

/// <summary>Draws indexed triangles from the geometry the RHI currently has bound.</summary>
[RenderCommand((int)RenderCommandKind.DrawIndexed, typeof(DrawIndexedCommandExecutor))]
public readonly struct DrawIndexedCommand
{
    /// <summary>Number of indices to draw.</summary>
    public readonly int IndexCount;

    /// <summary>Index of the first element in the bound index buffer.</summary>
    public readonly int StartIndex;

    /// <summary>Value added to every index before it is fetched from the vertex buffer.</summary>
    public readonly int BaseVertex;

    /// <summary>Creates the command.</summary>
    public DrawIndexedCommand(int indexCount, int startIndex, int baseVertex)
    {
        IndexCount = indexCount;
        StartIndex = startIndex;
        BaseVertex = baseVertex;
    }
}

internal static class DrawIndexedCommandExecutor
{
    public static void Execute(ReadOnlySpan<byte> param, ref CommandContext ctx)
    {
        var cmd = MemoryMarshal.Read<DrawIndexedCommand>(param);
        ctx.Device.DrawIndexed(cmd.IndexCount, cmd.StartIndex, cmd.BaseVertex);
    }
}
