using SilkEngine;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Project uploader that turns a material shader asset into a device shader + pipeline.</summary>
internal sealed class ShaderUploader : IAssetUploader
{
    public Type AssetType => typeof(Shader);

    public int UploadsPerFrame => ShaderCompileSettings.MaxCompilesPerFrame;

    public AssetUploadResult TryUpload(
        in AssetUploadContext context,
        out IRuntimeBinding binding
    )
    {
        binding = null!;
        if (!context.TryGetAsset<Shader>(out Shader shader))
            return AssetUploadResult.Failed;
        if (context.Device.RequiresSpirVShaders && shader.Data.VulkanSpirV.Length == 0)
        {
            Log.Debug(
                $"Shader asset {shader.AssetHandle} has no Vulkan SPIR-V artifact; "
                    + "its material shader is skipped on this backend."
            );
            return AssetUploadResult.Skipped;
        }

        ShaderHandle handle;
        try
        {
            handle = context.Device.CreateShader(
                new ShaderDesc(
                    shader.Data.VertexSource,
                    shader.Data.FragmentSource,
                    shader.Data.VulkanSpirV,
                    shader.Data.VertexEntry,
                    shader.Data.FragmentEntry,
                    shader.Data.LayoutId,
                    shader.Data.ArtifactFingerprint
                )
            );
        }
        catch (ShaderCompileException error)
        {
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
                    constantBlocks: MaterialShaderLayout.CreateConstantBlocks(),
                    vertexLayout: VertexLayout.Position3Normal3UV2
                )
            );
        }
        catch (RenderDeviceException error)
        {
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
