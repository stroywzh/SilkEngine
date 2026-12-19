using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Inputs and services available to a pass while it records one frame.</summary>
public sealed class RenderPassContext
{
    internal RenderPassContext(FrameContext frame, ICommandBuffer commands,
        FrameParameters parameters, RenderGraphFrameScope graphResources,
        IRenderResourceTable assetBindings)
    {
        Frame = frame;
        Commands = commands;
        Parameters = parameters;
        GraphResources = graphResources;
        AssetBindings = assetBindings;
    }

    /// <summary>Gets the read-only frame snapshot being recorded.</summary>
    public FrameContext Frame { get; }

    /// <summary>Gets the command buffer leased for this frame.</summary>
    public ICommandBuffer Commands { get; }

    /// <summary>Gets the typed parameter values written within this frame.</summary>
    public FrameParameters Parameters { get; }

    /// <summary>Gets the frame's logical graph resources; their handles are invalid once the frame ends.</summary>
    public RenderGraphFrameScope GraphResources { get; }

    /// <summary>Gets the live asset bindings available for resolving render handles.</summary>
    public IRenderResourceTable AssetBindings { get; }
}
