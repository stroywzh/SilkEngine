using System.Runtime.InteropServices;

namespace SilkEngine.Rendering.BuiltIn;

/// <summary>Draws a linear color texture full-screen and encodes it to sRGB for the window.</summary>
internal sealed class SrgbPresentProgram : IDisposable
{
    private const string VertexShaderSource = """
        #version 330
        layout (location = 0) in vec2 aPosition;
        out vec2 vUV;
        void main()
        {
            vUV = aPosition * 0.5 + 0.5;
            gl_Position = vec4(aPosition, 0.0, 1.0);
        }
        """;

    private const string FragmentShaderSource = """
        #version 330
        in vec2 vUV;
        uniform sampler2D uSource;
        out vec4 FragColor;
        vec3 ToSrgb(vec3 value)
        {
            vec3 low = value * 12.92;
            vec3 high = 1.055 * pow(value, vec3(1.0 / 2.4)) - 0.055;
            return mix(low, high, step(vec3(0.0031308), value));
        }
        void main()
        {
            vec4 linear = texture(uSource, vUV);
            FragColor = vec4(ToSrgb(linear.rgb), linear.a);
        }
        """;

    private readonly IRenderDevice _device;
    private readonly BufferHandle _quad;
    private readonly ShaderHandle _shader;
    private readonly PipelineStateHandle _pipeline;
    private bool _disposed;

    private SrgbPresentProgram(
        IRenderDevice device,
        BufferHandle quad,
        ShaderHandle shader,
        PipelineStateHandle pipeline
    )
    {
        _device = device;
        _quad = quad;
        _shader = shader;
        _pipeline = pipeline;
    }

    internal static SrgbPresentProgram Create(IRenderDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        BufferHandle buffer = default;
        bool bufferCreated = false;
        try
        {
            buffer = device.CreateBuffer(
                new BufferDesc(
                    TexturedQuad.VertexCount * (int)TexturedQuad.StrideBytes,
                    BufferUsage.Vertex
                )
            );
            bufferCreated = true;
            device.UpdateBuffer(buffer, MemoryMarshal.AsBytes(TexturedQuad.Vertices));

            ShaderHandle shader = device.CreateShader(
                new ShaderDesc(VertexShaderSource, FragmentShaderSource)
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
                        blend: BlendMode.None
                    )
                );
                return new SrgbPresentProgram(device, buffer, shader, pipeline);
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
                device.DestroyBuffer(buffer);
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
            TexturedQuad.StrideBytes,
            VertexLayout.Position2
        );
        commands.Record(in bindVertex);

        var bindTexture = new BindTextureCommand(source, 0);
        commands.Record(in bindTexture);

        var draw = new DrawCommand(TexturedQuad.VertexCount, 0);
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
    }
}
