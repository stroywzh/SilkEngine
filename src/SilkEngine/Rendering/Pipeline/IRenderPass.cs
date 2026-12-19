namespace SilkEngine.Rendering;

/// <summary>A render pass that declares its frame parameters and graph resources, then records its work.</summary>
public interface IRenderPass
{
    /// <summary>Declares the frame parameters and graph resources this pass consumes or produces.</summary>
    void Configure(PassConfigurationBuilder builder);

    /// <summary>Records this pass's commands for one frame.</summary>
    void Execute(RenderPassContext context);
}
