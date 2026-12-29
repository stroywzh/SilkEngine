using SilkEngine.Rendering;

namespace SilkEngine.Rendering.Tests.Rendering;

internal class TestDevice : IRenderDevice
{
    private uint _nextHandle;
    public int ShaderCreations { get; private set; }
    public int TextureCreations { get; private set; }
    public int PipelineStateCreations { get; private set; }

    protected uint NextHandle() => ++_nextHandle;

    public virtual void WaitIdle() { }

    public virtual RenderTargetHandle CreateRenderTarget(in RenderTargetDesc desc) =>
        new(NextHandle());

    public virtual void DestroyRenderTarget(RenderTargetHandle target) { }

    public virtual TextureHandle GetRenderTargetColorTexture(RenderTargetHandle target) =>
        new(NextHandle());

    public virtual void BindRenderTarget(RenderTargetHandle target) =>
        throw new NotSupportedException();

    public virtual void UnbindRenderTarget() => throw new NotSupportedException();

    public virtual void SetViewport(int x, int y, int width, int height) =>
        throw new NotSupportedException();

    public virtual void SetScissor(int x, int y, int w, int h) =>
        throw new NotSupportedException();

    public virtual void ClearColor(Color color) => throw new NotSupportedException();

    public virtual void ClearDepth(float depth) => throw new NotSupportedException();

    public virtual BufferHandle CreateBuffer(in BufferDesc desc) => new(NextHandle());

    public virtual void UpdateBuffer(BufferHandle buffer, ReadOnlySpan<byte> data, int offsetBytes = 0) { }

    public virtual void DestroyBuffer(BufferHandle buffer) { }

    public virtual void BindVertexBuffer(BufferHandle buffer, uint stride) =>
        throw new NotSupportedException();

    public virtual void BindIndexBuffer(BufferHandle buffer, IndexFormat format) =>
        throw new NotSupportedException();

    public virtual TextureHandle CreateTexture(
        int width,
        int height,
        ReadOnlySpan<byte> rgbaPixels
    ) => new(NextHandle());

    public virtual TextureHandle CreateTexture(in TextureDesc desc)
    {
        TextureCreations++;
        return new(NextHandle());
    }

    public virtual void BindTexture(uint slot, TextureHandle texture) =>
        throw new NotSupportedException();

    public virtual void BindConstantBuffer(
        ushort binding,
        BufferHandle buffer,
        uint offsetBytes,
        uint sizeBytes
    ) => throw new NotSupportedException();

    public virtual ShaderHandle CreateShader(in ShaderDesc desc)
    {
        ShaderCreations++;
        return new(NextHandle());
    }

    public virtual PipelineStateHandle CreatePipelineState(in PipelineStateDesc desc)
    {
        PipelineStateCreations++;
        return new(NextHandle());
    }

    public virtual void SetPipelineState(PipelineStateHandle pipelineState) =>
        throw new NotSupportedException();

    public virtual void DestroyTexture(TextureHandle texture) { }

    public virtual void DestroyShader(ShaderHandle shader) { }

    public virtual void DestroyPipelineState(PipelineStateHandle pipelineState) { }

    public virtual void DrawIndexed(int indexCount, int startIndex, int baseVertex) =>
        throw new NotSupportedException();

    public virtual void Draw(int vertexCount, int startVertex) =>
        throw new NotSupportedException();

    public virtual void Barrier() => throw new NotSupportedException();

    public virtual void Dispose() { }
}
