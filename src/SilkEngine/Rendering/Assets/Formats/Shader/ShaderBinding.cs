

namespace SilkEngine.Rendering.Assets;

/// <summary>Runtime binding of one compiled shader: the shader asset, its device program and its material pipeline state.</summary>
public sealed class ShaderBinding : IShaderBinding
{
    /// <summary>The compiled shader asset.</summary>
    public required Shader Shader { get; init; }

    /// <summary>Device shader program owned by this binding.</summary>
    public required ShaderHandle Handle { get; init; }

    /// <summary>Pipeline state built over <see cref="Handle"/> for the material shader layout.</summary>
    public required PipelineStateHandle PipelineState { get; init; }

    /// <summary>Concrete binding type.</summary>
    public Type BindingType => typeof(ShaderBinding);

    /// <summary>Destroys the pipeline state and the device shader program; called on the render thread.</summary>
    public void Destroy(IRenderDevice device)
    {
        device.DestroyPipelineState(PipelineState);
        device.DestroyShader(Handle);
    }
}
