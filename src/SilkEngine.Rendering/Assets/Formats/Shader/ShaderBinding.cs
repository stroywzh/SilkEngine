

using System.Runtime.ExceptionServices;

namespace SilkEngine.Rendering.Assets;

/// <summary>Runtime binding of one compiled shader: the shader asset, its device shader program and its material pipeline state.</summary>
public sealed class ShaderBinding : IShaderBinding
{
    /// <summary>The compiled shader asset.</summary>
    public required Shader Shader { get; init; }

    /// <summary>Device shader program owned by this binding.</summary>
    public required ShaderHandle Handle { get; init; }

    /// <summary>Pipeline state built over <see cref="Handle"/> for the material shader layout.</summary>
    public required PipelineStateHandle PipelineState { get; init; }

    /// <summary>Destroys the pipeline state and the device shader program; called on the render thread.</summary>
    /// <remarks>A failing destroy does not stop the other resource from being released; the first failure is
    /// rethrown after both attempts.</remarks>
    public void Destroy(IRenderDevice device)
    {
        Exception? firstFailure = null;

        try
        {
            device.DestroyPipelineState(PipelineState);
        }
        catch (Exception error)
        {
            firstFailure = error;
        }

        try
        {
            device.DestroyShader(Handle);
        }
        catch (Exception error)
        {
            firstFailure ??= error;
        }

        if (firstFailure is not null)
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
    }
}
