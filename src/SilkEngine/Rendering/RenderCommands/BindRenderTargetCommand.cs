using System.Runtime.InteropServices;

using SilkEngine.Rendering.Attributes;

namespace SilkEngine.Rendering;

/// <summary>Binds one render target for subsequent state, clear and draw commands.</summary>
[RenderCommand((int)RenderCommandKind.BindRenderTarget, typeof(BindRenderTargetExecutor))]
public readonly struct BindRenderTargetCommand
{
    /// <summary>Render target to bind.</summary>
    public readonly RenderTargetHandle Target;

    /// <summary>Creates the command.</summary>
    public BindRenderTargetCommand(RenderTargetHandle target) => Target = target;
}

internal static class BindRenderTargetExecutor
{
    public static void Execute(ReadOnlySpan<byte> param, ref CommandContext ctx)
    {
        var cmd = MemoryMarshal.Read<BindRenderTargetCommand>(param);
        ctx.Device.BindRenderTarget(cmd.Target);
    }
}
