using System.Runtime.InteropServices;

namespace SilkEngine.Rendering.BuiltIn;

/// <summary>Draws a linear color texture full-screen and encodes it to sRGB for the window.</summary>
internal sealed class SrgbPresentProgram : IDisposable
{
    private const uint StrideBytes = 2 * sizeof(float);
    private const int VertexCount = 6;
    private static ReadOnlySpan<float> Vertices =>
        [-1f, -1f, 1f, -1f, 1f, 1f, -1f, -1f, 1f, 1f, -1f, 1f];

    private readonly IRenderDevice _device;
    private readonly BufferHandle _quad;
    private readonly BufferHandle _constants;
    private readonly ShaderHandle _shader;
    private readonly PipelineStateHandle _pipeline;
    private bool _disposed;

    private SrgbPresentProgram(
        IRenderDevice device,
        BufferHandle quad,
        BufferHandle constants,
        ShaderHandle shader,
        PipelineStateHandle pipeline
    )
    {
        _device = device;
        _quad = quad;
        _constants = constants;
        _shader = shader;
        _pipeline = pipeline;
    }

    internal static SrgbPresentProgram Create(IRenderDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        BufferHandle buffer = default;
        bool bufferCreated = false;
        BufferHandle constants = default;
        bool constantsCreated = false;
        try
        {
            buffer = device.CreateBuffer(
                new BufferDesc(
                    VertexCount * (int)StrideBytes,
                    BufferUsage.Vertex
                )
            );
            bufferCreated = true;
            device.UpdateBuffer(buffer, MemoryMarshal.AsBytes(Vertices));
            byte[] constantBytes = new byte[16];
            for (int i = 0; i < 4; i++)
            {
                MemoryMarshal.Write(constantBytes.AsSpan(i * 4), 1f);
            }
            constants = device.CreateBuffer(
                new BufferDesc(constantBytes.Length, BufferUsage.Uniform)
            );
            constantsCreated = true;
            device.UpdateBuffer(constants, constantBytes);

            ShaderHandle shader = device.CreateShader(
                new ShaderDesc(
                    BuiltInPresentShader.VertexSource,
                    BuiltInPresentShader.FragmentSource,
                    BuiltInPresentShader.CreateSpirv(),
                    BuiltInPresentShader.VertexEntry,
                    BuiltInPresentShader.FragmentEntry,
                    BuiltInPresentShader.LayoutId,
                    BuiltInPresentShader.ArtifactFingerprint
                )
            );
            try
            {
                PipelineStateHandle pipeline = device.CreatePipelineState(
                    new PipelineStateDesc(
                        shader,
                        PrimitiveTopology.TriangleList,
                        CullMode.None,
                        depthTest: false,
                        depthWrite: false,
                        blend: BlendMode.None,
                        constantBlocks: new[] { new ConstantBlockDesc("OutputParams", 0, 16) },
                        vertexLayout: VertexLayout.Position2
                    )
                );
                return new SrgbPresentProgram(device, buffer, constants, shader, pipeline);
            }
            catch
            {
                device.DestroyShader(shader);
                throw;
            }
        }
        catch
        {
            if (bufferCreated)
            {
                device.DestroyBuffer(buffer);
            }
            if (constantsCreated)
            {
                device.DestroyBuffer(constants);
            }
            throw;
        }
    }

    internal void Record(ICommandBuffer commands, TextureHandle source)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var setPipeline = new SetPipelineStateCommand(_pipeline);
        commands.Record(in setPipeline);

        var bindVertex = new BindVertexBufferCommand(
            _quad,
            StrideBytes,
            VertexLayout.Position2
        );
        commands.Record(in bindVertex);

        var bindConstants = new SetConstantBufferCommand(_constants, 0, 16, 0);
        commands.Record(in bindConstants);

        var bindTexture = new BindTextureCommand(source, 0);
        commands.Record(in bindTexture);

        var draw = new DrawCommand(VertexCount, 0);
        commands.Record(in draw);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _device.DestroyPipelineState(_pipeline);
        _device.DestroyShader(_shader);
        _device.DestroyBuffer(_quad);
        _device.DestroyBuffer(_constants);
    }
}
