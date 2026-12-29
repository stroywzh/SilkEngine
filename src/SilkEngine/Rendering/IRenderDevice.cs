namespace SilkEngine.Rendering;

/// <summary>The rendering device: owns graphics resources and executes recorded commands.</summary>
public interface IRenderDevice : IDisposable
{
    /// <summary>True when this device requires prebuilt SPIR-V shader artifacts instead of GLSL source.</summary>
    bool RequiresSpirVShaders => false;

    /// <summary>Blocks until the device has finished its queued work (best effort).</summary>
    void WaitIdle();

    // RenderTarget
    /// <summary>Creates an offscreen render target owned by this device.</summary>
    RenderTargetHandle CreateRenderTarget(in RenderTargetDesc desc);

    /// <summary>Releases a render target and its attachments; unknown handles are ignored.</summary>
    void DestroyRenderTarget(RenderTargetHandle target);

    /// <summary>Gets a borrowed texture view of a render target's color attachment; the target owns it.</summary>
    TextureHandle GetRenderTargetColorTexture(RenderTargetHandle target);

    void BindRenderTarget(RenderTargetHandle target);

    void UnbindRenderTarget();

    // Viewport / scissor
    /// <summary>Sets the viewport rectangle in pixels.</summary>
    void SetViewport(int x, int y, int width, int height);

    void SetScissor(int x, int y, int w, int h);

    // Clear (semantic operation on the currently bound RT)
    void ClearColor(Color color);

    /// <summary>Clears the depth buffer of the bound render target; the depth write mask does not affect the clear.</summary>
    void ClearDepth(float depth);

    // Resources: buffer / texture / shader / single PSO
    /// <summary>Creates a buffer and returns its handle.</summary>
    BufferHandle CreateBuffer(in BufferDesc desc);

    /// <summary>Uploads bytes into an existing buffer.</summary>
    void UpdateBuffer(BufferHandle buffer, ReadOnlySpan<byte> data, int offsetBytes = 0);

    /// <summary>Releases a buffer; unknown handles are ignored.</summary>
    void DestroyBuffer(BufferHandle buffer);

    /// <summary>Binds a vertex buffer whose vertices are two-float positions.</summary>
    /// <exception cref="ArgumentException">The handle is unknown or is not a vertex buffer.</exception>
    void BindVertexBuffer(BufferHandle buffer, uint stride);

    /// <summary>Binds a vertex buffer with the given interleaved layout and stride.</summary>
    /// <remarks>
    /// The default implementation forwards <see cref="VertexLayout.Position2"/> to the two-argument overload so
    /// existing devices keep working; every other layout is rejected.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// The handle is unknown or is not a vertex buffer, or the stride does not match the layout.
    /// </exception>
    /// <exception cref="NotSupportedException">The device does not support the requested layout.</exception>
    void BindVertexBuffer(BufferHandle buffer, uint stride, VertexLayout layout)
    {
        if (layout != VertexLayout.Position2)
        {
            throw new NotSupportedException(
                $"This device does not support the vertex layout {layout}."
            );
        }

        BindVertexBuffer(buffer, stride);
    }

    /// <summary>Binds an index buffer and remembers its element format.</summary>
    void BindIndexBuffer(BufferHandle buffer, IndexFormat format);

    /// <summary>Creates a 2D RGBA8 texture from 8-bit pixels.</summary>
    TextureHandle CreateTexture(int width, int height, ReadOnlySpan<byte> rgbaPixels);

    /// <summary>Creates a texture from a full descriptor (format, color space, mip count and pixels).</summary>
    /// <exception cref="NotSupportedException">The descriptor's format is not implemented by this device.</exception>
    TextureHandle CreateTexture(in TextureDesc desc);

    /// <summary>Binds a texture to a texture slot.</summary>
    void BindTexture(uint slot, TextureHandle texture);

    /// <summary>Binds a byte range of a uniform buffer to a constant-binding point.</summary>
    /// <param name="binding">Constant-binding point used by the shader's uniform block.</param>
    /// <param name="buffer">Uniform buffer created with <see cref="BufferUsage.Uniform"/>.</param>
    /// <param name="offsetBytes">Byte offset of the range; must satisfy the device's uniform alignment.</param>
    /// <param name="sizeBytes">Size of the range in bytes.</param>
    /// <exception cref="ArgumentException">The buffer handle is unknown or not a uniform buffer.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The range is empty, exceeds the buffer, or the offset is misaligned.
    /// </exception>
    void BindConstantBuffer(ushort binding, BufferHandle buffer, uint offsetBytes, uint sizeBytes);

    /// <summary>Compiles and links a shader program.</summary>
    /// <exception cref="ShaderCompileException">Compilation or linking failed.</exception>
    ShaderHandle CreateShader(in ShaderDesc desc);

    /// <summary>Creates an immutable pipeline state over an existing shader.</summary>
    PipelineStateHandle CreatePipelineState(in PipelineStateDesc desc);

    /// <summary>Applies a pipeline state (program, culling, depth, blending, topology).</summary>
    void SetPipelineState(PipelineStateHandle pipelineState);

    /// <summary>Releases a texture; unknown handles are ignored.</summary>
    void DestroyTexture(TextureHandle texture);

    /// <summary>Releases a shader; unknown handles are ignored.</summary>
    void DestroyShader(ShaderHandle shader);

    /// <summary>Releases a pipeline state; unknown handles are ignored.</summary>
    void DestroyPipelineState(PipelineStateHandle pipelineState);

    // Draw
    void DrawIndexed(int indexCount, int startIndex, int baseVertex);

    void Draw(int vertexCount, int startVertex);

    void Barrier();
}
