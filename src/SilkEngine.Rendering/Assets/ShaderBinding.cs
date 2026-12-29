using System.Runtime.ExceptionServices;
using SilkEngine;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Project material shader resource with target-compatible BuiltIn pipelines.</summary>
internal sealed class ShaderBinding : IShaderResource
{
    public required Shader Shader { get; init; }

    public required ShaderHandle Handle { get; init; }

    public required PipelineStateHandle PipelineState { get; init; }

    private PipelineStateHandle _offscreenPipeline;
    private uint _offscreenTargetId;

    public PipelineStateHandle GetPipelineState(IRenderDevice device, RenderTargetHandle target)
    {
        if (target.Id == 0)
            return PipelineState;
        if (_offscreenTargetId == target.Id && _offscreenPipeline.Id != 0)
            return _offscreenPipeline;
        if (_offscreenPipeline.Id != 0)
            device.DestroyPipelineState(_offscreenPipeline);
        _offscreenPipeline = device.CreatePipelineState(
            new PipelineStateDesc(
                Handle,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: true,
                depthWrite: true,
                blend: BlendMode.None,
                constantBlocks: MaterialShaderLayout.CreateConstantBlocks(),
                vertexLayout: VertexLayout.Position3Normal3UV2,
                target: target
            )
        );
        _offscreenTargetId = target.Id;
        return _offscreenPipeline;
    }

    public void Destroy(IRenderDevice device)
    {
        Exception? firstFailure = null;
        try
        {
            if (_offscreenPipeline.Id != 0)
            {
                PipelineStateHandle offscreen = _offscreenPipeline;
                _offscreenPipeline = default;
                _offscreenTargetId = 0;
                device.DestroyPipelineState(offscreen);
            }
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
