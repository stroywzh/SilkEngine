using System.Runtime.InteropServices;
using SilkEngine;
using SilkEngine.Asset;
using SilkEngine.Editor.Shaders;
using SilkEngine.Rendering;
using SilkEngine.Rendering.BuiltIn;

namespace SandBox;

/// <summary>Project-side textured triangle pipeline exercising UBO and texture bindings on both backends.</summary>
internal sealed class TexturedTriangleProbePipeline : RenderPipelineBase
{
    private readonly CompiledShader _compiled;
    private int _width;
    private int _height;
    private BufferHandle _vertices;
    private BufferHandle _indices;
    private BufferHandle _camera;
    private BufferHandle _drawConstants;
    private TextureHandle _texture;
    private ShaderHandle _shader;
    private PipelineStateHandle _pipeline;

    internal TexturedTriangleProbePipeline(CompiledShader compiled) => _compiled = compiled;

    public override string Name => "Textured Triangle Probe Pipeline";

    protected override void OnInitializeCore()
    {
        float[] vertices =
        [
            -0.8f, -0.8f, 0f, 0f, 0f, 1f, 0f, 0f,
            0.8f, -0.8f, 0f, 0f, 0f, 1f, 1f, 0f,
            0f, 0.8f, 0f, 0f, 0f, 1f, 0.5f, 1f,
        ];
        ReadOnlySpan<byte> vertexBytes = MemoryMarshal.AsBytes(vertices.AsSpan());
        _vertices = Device.CreateBuffer(new BufferDesc(vertexBytes.Length, BufferUsage.Vertex));
        Device.UpdateBuffer(_vertices, vertexBytes);
        byte[] indices = [0, 0, 1, 0, 2, 0];
        _indices = Device.CreateBuffer(new BufferDesc(indices.Length, BufferUsage.Index));
        Device.UpdateBuffer(_indices, indices);

        var camera = new CameraFrameConstants(Float4x4.Identity);
        byte[] cameraBytes = new byte[CameraFrameConstants.SizeBytes];
        MemoryMarshal.Write(cameraBytes, in camera);
        _camera = Device.CreateBuffer(new BufferDesc(cameraBytes.Length, BufferUsage.Uniform));
        Device.UpdateBuffer(_camera, cameraBytes);
        var draw = new MeshDrawConstants(Float4x4.Identity, new Color(1f, 1f, 1f, 1f));
        byte[] drawBytes = new byte[MeshDrawConstants.SizeBytes];
        MemoryMarshal.Write(drawBytes, in draw);
        _drawConstants = Device.CreateBuffer(new BufferDesc(drawBytes.Length, BufferUsage.Uniform));
        Device.UpdateBuffer(_drawConstants, drawBytes);

        byte[] pixels = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255];
        _texture = Device.CreateTexture(
            new TextureDesc(2, 2, TextureFormat.RGBA32, TextureColorSpace.SRGB, 1, pixels)
        );
        _shader = Device.CreateShader(
            new ShaderDesc(
                _compiled.VertexGlsl,
                _compiled.FragmentGlsl,
                _compiled.SpirV,
                _compiled.VertexEntry,
                _compiled.FragmentEntry,
                "yotsuba.mesh.pos3n3uv2.v1",
                "probe"
            )
        );
        _pipeline = Device.CreatePipelineState(
            new PipelineStateDesc(
                _shader,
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

    protected override void OnDisposeCore()
    {
        Device.DestroyPipelineState(_pipeline);
        Device.DestroyShader(_shader);
        Device.DestroyTexture(_texture);
        Device.DestroyBuffer(_drawConstants);
        Device.DestroyBuffer(_camera);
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
        var clearDepth = new ClearDepthCommand(window, 1f);
        commands.Record(in clearDepth);
        var pipeline = new SetPipelineStateCommand(_pipeline);
        commands.Record(in pipeline);
        var vertexBuffer = new BindVertexBufferCommand(
            _vertices,
            VertexLayouts.Position3Normal3UV2StrideBytes,
            VertexLayout.Position3Normal3UV2
        );
        commands.Record(in vertexBuffer);
        var indexBuffer = new BindIndexBufferCommand(_indices, IndexFormat.UInt16);
        commands.Record(in indexBuffer);
        var camera = new SetConstantBufferCommand(
            _camera,
            0,
            CameraFrameConstants.SizeBytes,
            ShaderConstantBindings.Frame
        );
        commands.Record(in camera);
        var draw = new SetConstantBufferCommand(
            _drawConstants,
            0,
            MeshDrawConstants.SizeBytes,
            ShaderConstantBindings.Draw
        );
        commands.Record(in draw);
        var texture = new BindTextureCommand(_texture, 0);
        commands.Record(in texture);
        var indexed = new DrawIndexedCommand(3, 0, 0);
        commands.Record(in indexed);
    }
}
