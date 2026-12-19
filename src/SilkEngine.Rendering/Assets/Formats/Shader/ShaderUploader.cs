using SilkEngine.Rendering.BuiltIn;

namespace SilkEngine.Rendering.Assets;

/// <summary>Compiles shader assets into device programs on the render thread.</summary>
/// <remarks>
/// <para>Compilation is bounded per frame by <see cref="ShaderCompileSettings.MaxCompilesPerFrame"/>; the binding
/// table defers shaders beyond the budget to a later frame without consuming their payload.</para>
/// <para>A material shader must declare the <see cref="MaterialShaderLayout"/> blocks and is drawn with the built-in
/// opaque state (triangle list, depth test and write, no culling, no blending). A source that does not compile or
/// link, or that breaks the block contract, fails its upload and leaves the asset unbound; the renderer then falls
/// back to its built-in shader. Device contract failures propagate and fail the frame.</para>
/// </remarks>
internal sealed class ShaderUploader : IAssetUploader
{
    /// <inheritdoc />
    public Type AssetType => typeof(Shader);

    /// <inheritdoc />
    public int UploadsPerFrame => ShaderCompileSettings.MaxCompilesPerFrame;

    /// <inheritdoc />
    public AssetUploadResult TryUpload(in AssetUploadContext context, out IRuntimeBinding binding)
    {
        binding = null!;

        if (!context.TryGetAsset<Shader>(out Shader shader))
            return AssetUploadResult.Failed;

        ShaderHandle handle;
        try
        {
            handle = context.Device.CreateShader(
                new ShaderDesc(shader.Data.VertexSource, shader.Data.FragmentSource)
            );
        }
        catch (ShaderCompileException error)
        {
            // Source-level failure: the asset stays unbound and its materials fall back to the built-in shader.
            Log.Exception(error);
            return AssetUploadResult.Failed;
        }

        PipelineStateHandle pipelineState;
        try
        {
            pipelineState = context.Device.CreatePipelineState(
                new PipelineStateDesc(
                    handle,
                    PrimitiveTopology.TriangleList,
                    CullMode.None,
                    depthTest: true,
                    depthWrite: true,
                    blend: BlendMode.None,
                    constantBlocks: MaterialShaderLayout.CreateConstantBlocks()
                )
            );
        }
        catch (RenderDeviceException error)
        {
            // Compiled, but does not declare the material blocks: a shader content failure, not a device one.
            context.Device.DestroyShader(handle);
            Log.Exception(error);
            return AssetUploadResult.Failed;
        }
        catch
        {
            context.Device.DestroyShader(handle);
            throw;
        }

        binding = new ShaderBinding
        {
            Shader = shader,
            Handle = handle,
            PipelineState = pipelineState,
        };
        return AssetUploadResult.Uploaded;
    }
}
