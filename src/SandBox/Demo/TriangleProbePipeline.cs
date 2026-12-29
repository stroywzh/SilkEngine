using SilkEngine;
using SilkEngine.Editor.Shaders;
using SilkEngine.Rendering;

namespace SandBox;

/// <summary>Project-side triangle pipeline shared by the OpenGL and Vulkan probe processes.</summary>
internal sealed class TriangleProbePipeline : RenderPipelineBase
{
    private readonly CompiledShader _compiled;
    private int _width;
    private int _height;
    private BufferHandle _vertices;
    private BufferHandle _indices;
    private ShaderHandle _shader;
    private PipelineStateHandle _pipeline;

    internal TriangleProbePipeline(CompiledShader compiled) => _compiled = compiled;

    public override string Name => "Triangle Probe Pipeline";

    protected override void OnInitializeCore()
    {
        ReadOnlySpan<float> vertices = [-0.8f, -0.8f, 0.8f, -0.8f, 0f, 0.8f];
        ReadOnlySpan<byte> bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(vertices);
        _vertices = Device.CreateBuffer(new BufferDesc(bytes.Length, BufferUsage.Vertex));
        Device.UpdateBuffer(_vertices, bytes);
        byte[] indices = [0, 0, 1, 0, 2, 0];
        _indices = Device.CreateBuffer(new BufferDesc(indices.Length, BufferUsage.Index));
        Device.UpdateBuffer(_indices, indices);
        _shader = Device.CreateShader(
            new ShaderDesc(
                _compiled.VertexGlsl,
                _compiled.FragmentGlsl,
                _compiled.SpirV,
                _compiled.VertexEntry,
                _compiled.FragmentEntry,
                "yotsuba.triangle.pos2.v1",
                "probe"
            )
        );
        _pipeline = Device.CreatePipelineState(
            new PipelineStateDesc(
                _shader,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: false,
                depthWrite: false,
                blend: BlendMode.None,
                constantBlocks: default,
                vertexLayout: VertexLayout.Position2
            )
        );
    }

    protected override void OnDisposeCore()
    {
        Device.DestroyPipelineState(_pipeline);
        Device.DestroyShader(_shader);
        Device.DestroyBuffer(_indices);
        Device.DestroyBuffer(_vertices);
    }

    protected override void OnResize(int width, int height)
    {
        _width = width;
        _height = height;
    }

    protected override void RecordCommands(ICommandBuffer commands, FrameContext context)
    {
        if (_width <= 0 || _height <= 0)
            return;
        var window = new RenderTargetHandle(0);
        var bind = new BindRenderTargetCommand(window);
        commands.Record(in bind);
        var viewport = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in viewport);
        var clear = new ClearColorCommand(window, new Color(0.08f, 0.09f, 0.12f, 1f));
        commands.Record(in clear);
        var pipeline = new SetPipelineStateCommand(_pipeline);
        commands.Record(in pipeline);
        var vertexBuffer = new BindVertexBufferCommand(
            _vertices,
            VertexLayouts.Position2StrideBytes,
            VertexLayout.Position2
        );
        commands.Record(in vertexBuffer);
        var indexBuffer = new BindIndexBufferCommand(_indices, IndexFormat.UInt16);
        commands.Record(in indexBuffer);
        var draw = new DrawIndexedCommand(3, 0, 0);
        commands.Record(in draw);
    }
}
