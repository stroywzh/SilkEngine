using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Inputs and services available to a pass while it records one frame.</summary>
public sealed class RenderPassContext
{
    private readonly IRenderGraphResourceResolver? _resourceResolver;

    internal RenderPassContext(FrameContext frame, ICommandBuffer commands,
        FrameParameters parameters, RenderGraphFrameScope graphResources,
        IRenderResourceTable assetBindings, IRenderGraphResourceResolver? resourceResolver)
    {
        Frame = frame;
        Commands = commands;
        Parameters = parameters;
        GraphResources = graphResources;
        AssetBindings = assetBindings;
        _resourceResolver = resourceResolver;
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

    /// <summary>Gets the device render target materialized for a declared transient graph resource.</summary>
    /// <exception cref="InvalidOperationException">No graph resource resolver was supplied for this frame.</exception>
    public RenderTargetHandle GetRenderTarget(GraphResourceKey key)
    {
        GraphResources.GetResource(key);
        return _resourceResolver is null
            ? throw new InvalidOperationException("This pass has no graph resource resolver.")
            : _resourceResolver.GetRenderTarget(key);
    }

    /// <summary>Gets a borrowed color-texture view of a materialized graph render target for sampling this frame.</summary>
    public TextureHandle GetTexture(GraphResourceKey key)
    {
        GraphResources.GetResource(key);
        return _resourceResolver is null
            ? throw new InvalidOperationException("This pass has no graph resource resolver.")
            : _resourceResolver.GetTexture(key);
    }
}
