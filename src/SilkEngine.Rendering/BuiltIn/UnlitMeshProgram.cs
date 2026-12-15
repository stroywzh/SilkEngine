using System.Runtime.CompilerServices;

using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering.BuiltIn;

/// <summary>
/// Built-in mesh draw program: draws indexed meshes whose vertices use the 32-byte position/normal/uv layout,
/// transformed by a per-frame camera matrix and tinted per draw. It serves both the built-in unlit pipeline state
/// and external material shader pipeline states through the shared <see cref="MaterialShaderLayout"/> blocks.
/// </summary>
/// <remarks>
/// Render thread only. The program owns its shader, pipeline state and constant buffer; release them
/// with <see cref="Dispose"/>. One frame is recorded as <see cref="BeginFrame"/>, zero or more
/// <see cref="RecordDraw"/> or <see cref="RecordMaterialDraw"/> calls, then <see cref="EndFrame"/>.
/// </remarks>
public sealed class UnlitMeshProgram : IDisposable
{
    /// <summary>Texture slot the built-in material shaders sample the main texture from.</summary>
    public const uint TextureSlot = 0;

    private const string VertexShaderSource = """
        #version 330
        layout (location = 0) in vec3 aPosition;
        layout(std140) uniform CameraFrame
        {
            mat4 uViewProjection;
        };
        layout(std140) uniform MeshDraw
        {
            mat4 uWorld;
            vec4 uColor;
        };
        void main()
        {
            gl_Position = uViewProjection * (uWorld * vec4(aPosition, 1.0));
        }
        """;

    private const string FragmentShaderSource = """
        #version 330
        layout(std140) uniform MeshDraw
        {
            mat4 uWorld;
            vec4 uColor;
        };
        out vec4 FragColor;
        void main()
        {
            FragColor = uColor;
        }
        """;

    private readonly IRenderDevice _device;
    private readonly ShaderHandle _shader;
    private readonly PipelineStateHandle _pipelineState;
    private readonly ConstantArena _constants;
    private bool _frameOpen;
    private bool _disposed;

    private UnlitMeshProgram(
        IRenderDevice device,
        ShaderHandle shader,
        PipelineStateHandle pipelineState,
        ConstantArena constants
    )
    {
        _device = device;
        _shader = shader;
        _pipelineState = pipelineState;
        _constants = constants;
    }

    /// <summary>Creates the shader, the depth-tested pipeline state and the constant buffer.</summary>
    /// <param name="device">Device that owns the resources; it must support constant-buffer binding.</param>
    /// <returns>The program, to be released with <see cref="Dispose"/>.</returns>
    /// <exception cref="NotSupportedException">The device does not bind constant buffers.</exception>
    /// <exception cref="ShaderCompileException">Shader compilation or linking failed.</exception>
    /// <exception cref="RenderDeviceException">
    /// The CPU constant layout does not match the shader block, or the shader breaks the material block contract.
    /// </exception>
    public static UnlitMeshProgram Create(IRenderDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (device is not IConstantBufferBindingDevice || !device.Capabilities.SupportsConstantBuffers)
        {
            throw new NotSupportedException(
                "The built-in unlit mesh program requires a device with constant-buffer support."
            );
        }

        if (
            Unsafe.SizeOf<CameraFrameConstants>() != CameraFrameConstants.SizeBytes
            || Unsafe.SizeOf<MeshDrawConstants>() != MeshDrawConstants.SizeBytes
        )
        {
            throw new RenderDeviceException(
                $"Unlit mesh constants are {Unsafe.SizeOf<CameraFrameConstants>()}/"
                    + $"{Unsafe.SizeOf<MeshDrawConstants>()} B; expected "
                    + $"{CameraFrameConstants.SizeBytes}/{MeshDrawConstants.SizeBytes} B."
            );
        }

        var shader = device.CreateShader(new ShaderDesc(VertexShaderSource, FragmentShaderSource));
        try
        {
            var pipelineState = device.CreatePipelineState(
                new PipelineStateDesc(
                    shader,
                    PrimitiveTopology.TriangleList,
                    CullMode.None,
                    depthTest: true,
                    depthWrite: true,
                    blend: BlendMode.None,
                    constantBlocks: MaterialShaderLayout.CreateConstantBlocks()
                )
            );

            try
            {
                return new UnlitMeshProgram(
                    device,
                    shader,
                    pipelineState,
                    new ConstantArena(device)
                );
            }
            catch
            {
                device.DestroyPipelineState(pipelineState);
                throw;
            }
        }
        catch
        {
            device.DestroyShader(shader);
            throw;
        }
    }

    /// <summary>Writes this frame's camera matrix and binds its constant range; draws bind their own pipeline state.</summary>
    /// <param name="commands">Writable command buffer of the current frame.</param>
    /// <param name="frameIndex">Frame the constants belong to; selects the per-frame constant slice.</param>
    /// <param name="viewProjection">World-to-clip matrix of the camera.</param>
    /// <exception cref="InvalidOperationException">A frame is already open.</exception>
    /// <exception cref="ObjectDisposedException">The program was disposed.</exception>
    public void BeginFrame(ICommandBuffer commands, ulong frameIndex, in Float4x4 viewProjection)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_frameOpen)
            throw new InvalidOperationException("BeginFrame was already called for this frame.");

        _frameOpen = true;
        _constants.BeginFrame(frameIndex);

        uint offset = _constants.Write(new CameraFrameConstants(viewProjection));
        var setConstants = new SetConstantBufferCommand(
            _constants.Buffer,
            offset,
            CameraFrameConstants.SizeBytes,
            ShaderConstantBindings.Frame
        );
        commands.Record(in setConstants);
    }

    /// <summary>Records one indexed draw through the built-in unlit pipeline state (no texture).</summary>
    /// <param name="commands">Writable command buffer of the current frame.</param>
    /// <param name="mesh">Uploaded mesh; its stride must be 32 B.</param>
    /// <param name="world">Local-to-world matrix of this draw.</param>
    /// <param name="tint">Fragment tint and alpha.</param>
    /// <exception cref="InvalidOperationException">No frame is open.</exception>
    public void RecordDraw(ICommandBuffer commands, IMeshBinding mesh, in Float4x4 world, Color tint)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(mesh);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_frameOpen)
            throw new InvalidOperationException("BeginFrame must be called before RecordDraw.");

        var setPipeline = new SetPipelineStateCommand(_pipelineState);
        commands.Record(in setPipeline);

        RecordDrawCore(commands, mesh, world, tint);
    }

    /// <summary>Records one indexed draw through a material shader's pipeline state, sampling a texture at slot 0.</summary>
    /// <param name="commands">Writable command buffer of the current frame.</param>
    /// <param name="mesh">Uploaded mesh; its stride must be 32 B.</param>
    /// <param name="world">Local-to-world matrix of this draw.</param>
    /// <param name="tint">Fragment tint and alpha.</param>
    /// <param name="pipelineState">Pipeline state of the material shader (built for <see cref="MaterialShaderLayout"/>).</param>
    /// <param name="texture">Texture bound at <see cref="TextureSlot"/>.</param>
    /// <exception cref="InvalidOperationException">No frame is open.</exception>
    public void RecordMaterialDraw(
        ICommandBuffer commands,
        IMeshBinding mesh,
        in Float4x4 world,
        Color tint,
        PipelineStateHandle pipelineState,
        TextureHandle texture
    )
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(mesh);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_frameOpen)
            throw new InvalidOperationException("BeginFrame must be called before RecordDraw.");

        var setPipeline = new SetPipelineStateCommand(pipelineState);
        commands.Record(in setPipeline);

        var bindTexture = new BindTextureCommand(texture, TextureSlot);
        commands.Record(in bindTexture);

        RecordDrawCore(commands, mesh, world, tint);
    }

    // Pipeline state is set by the caller; then constants, geometry bindings and the indexed draw.
    private void RecordDrawCore(ICommandBuffer commands, IMeshBinding mesh, in Float4x4 world, Color tint)
    {
        uint offset = _constants.Write(new MeshDrawConstants(world, tint));
        var setConstants = new SetConstantBufferCommand(
            _constants.Buffer,
            offset,
            MeshDrawConstants.SizeBytes,
            ShaderConstantBindings.Draw
        );
        commands.Record(in setConstants);

        var bindVertex = new BindVertexBufferCommand(
            mesh.VertexBuffer,
            (uint)mesh.VertexStride,
            VertexLayout.Position3Normal3UV2
        );
        commands.Record(in bindVertex);

        var bindIndex = new BindIndexBufferCommand(mesh.IndexBuffer, mesh.IndexFormat);
        commands.Record(in bindIndex);

        var draw = new DrawIndexedCommand(mesh.IndexCount, 0, 0);
        commands.Record(in draw);
    }

    /// <summary>Uploads the constants written since <see cref="BeginFrame"/> and closes the frame.</summary>
    /// <exception cref="InvalidOperationException">No frame is open.</exception>
    public void EndFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_frameOpen)
            throw new InvalidOperationException("BeginFrame must be called before EndFrame.");

        _frameOpen = false;
        _constants.Upload();
    }

    /// <summary>Releases the shader, the pipeline state and the constant buffer.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _constants.Dispose();
        _device.DestroyPipelineState(_pipelineState);
        _device.DestroyShader(_shader);
    }
}
