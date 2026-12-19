namespace SilkEngine.Rendering;

/// <summary>Resolves graph-owned resources to device render targets for the current frame.</summary>
public interface IRenderGraphResourceResolver
{
    /// <summary>Gets the device render target materialized for a declared transient graph resource.</summary>
    RenderTargetHandle GetRenderTarget(GraphResourceKey key);

    /// <summary>Gets a borrowed color-texture view of a materialized render target for sampling this frame.</summary>
    TextureHandle GetTexture(GraphResourceKey key);
}
