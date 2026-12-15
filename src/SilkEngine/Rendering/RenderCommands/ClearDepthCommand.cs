using System.Runtime.InteropServices;

using SilkEngine.Rendering.Attributes;

namespace SilkEngine.Rendering;

/// <summary>Binds a render target and clears its depth buffer.</summary>
[RenderCommand((int)RenderCommandKind.ClearDepthStencil, typeof(ClearDepthCommandExecutor))]
public readonly struct ClearDepthCommand
{
    /// <summary>Target bound before the clear.</summary>
    public readonly RenderTargetHandle Target;

    /// <summary>Depth value the target is cleared to.</summary>
    public readonly float Depth;

    /// <summary>Creates the command.</summary>
    public ClearDepthCommand(RenderTargetHandle target, float depth)
    {
        Target = target;
        Depth = depth;
    }
}

internal static class ClearDepthCommandExecutor
{
    public static void Execute(ReadOnlySpan<byte> param, ref CommandContext ctx)
    {
        var cmd = MemoryMarshal.Read<ClearDepthCommand>(param);
        ctx.Device.BindRenderTarget(cmd.Target);
        ctx.Device.ClearDepth(cmd.Depth);
    }
}
