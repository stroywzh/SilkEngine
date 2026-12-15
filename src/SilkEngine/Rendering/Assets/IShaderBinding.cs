

namespace SilkEngine.Rendering.Assets;

/// <summary>Binding backed by a compiled material shader: the device program and its material pipeline state.</summary>
public interface IShaderBinding : IRuntimeBinding
{
    /// <summary>Device shader program owned by this binding.</summary>
    ShaderHandle Handle { get; }

    /// <summary>Pipeline state built over <see cref="Handle"/> for <see cref="MaterialShaderLayout"/>.</summary>
    PipelineStateHandle PipelineState { get; }
}
