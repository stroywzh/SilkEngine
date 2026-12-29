namespace SilkEngine.Rendering.Assets;

/// <summary>Render resource backed by a compiled material shader and its target-compatible pipelines.</summary>
public interface IShaderResource : IRuntimeBinding
{
    /// <summary>Device shader program owned by this resource.</summary>
    ShaderHandle Handle { get; }

    /// <summary>Default material pipeline state built over <see cref="Handle"/>.</summary>
    PipelineStateHandle PipelineState { get; }

    /// <summary>Gets the material pipeline compatible with <paramref name="target"/>.</summary>
    /// <param name="device">Device that creates and owns the pipeline state.</param>
    /// <param name="target">Target render pass the draw is recorded into; zero means the window.</param>
    PipelineStateHandle GetPipelineState(IRenderDevice device, RenderTargetHandle target) =>
        PipelineState;
}
