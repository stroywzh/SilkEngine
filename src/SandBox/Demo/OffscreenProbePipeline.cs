using System.Runtime.InteropServices;
using SilkEngine;
using SilkEngine.Asset;
using SilkEngine.Editor.Shaders;
using SilkEngine.Rendering;
using SilkEngine.Rendering.BuiltIn;

namespace SandBox;

/// <summary>Project pipeline: draw textured geometry to an offscreen color+depth target, then sample it to the window.</summary>
internal sealed class OffscreenProbePipeline : RenderPipelineBase
{
    private readonly CompiledShader _sceneShader;
    private readonly CompiledShader _outputShader;
    private int _width;
    private int _height;
    private int _targetWidth;
    private int _targetHeight;
    private RenderTargetHandle _sceneTarget;
    private BufferHandle _vertices;
    private BufferHandle _indices;
    private BufferHandle _camera;
    private BufferHandle _drawConstants;
    private BufferHandle _fullscreenVertices;
    private BufferHandle _outputConstants;
    private TextureHandle _texture;
    private TextureHandle _sceneColor;
    private ShaderHandle _sceneProgram;
    private ShaderHandle _outputProgram;
    private PipelineStateHandle _scenePipeline;
    private PipelineStateHandle _outputPipeline;

    internal OffscreenProbePipeline(CompiledShader sceneShader, CompiledShader outputShader)
    {
        _sceneShader = sceneShader;
        _outputShader = outputShader;
    }

    public override string Name => "Offscreen Probe Pipeline";

    protected override void OnInitializeCore()
    {
        _width = Application.WindowInitialSize.X;
        _height = Application.WindowInitialSize.Y;
        _sceneTarget = Device.CreateRenderTarget(
            new RenderTargetDesc(
                _width,
                _height,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: true,
                SampleCount: 1
            )
        );
        _targetWidth = _width;
        _targetHeight = _height;
        _sceneColor = Device.GetRenderTargetColorTexture(_sceneTarget);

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
        float[] fullscreen = [-1f, -1f, 3f, -1f, -1f, 3f];
        ReadOnlySpan<byte> fullscreenBytes = MemoryMarshal.AsBytes(fullscreen.AsSpan());
        _fullscreenVertices = Device.CreateBuffer(new BufferDesc(fullscreenBytes.Length, BufferUsage.Vertex));
        Device.UpdateBuffer(_fullscreenVertices, fullscreenBytes);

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
        byte[] outputBytes = new byte[16];
        for (int i = 0; i < 4; i++)
            MemoryMarshal.Write(outputBytes.AsSpan(i * 4), 1f);
        _outputConstants = Device.CreateBuffer(new BufferDesc(outputBytes.Length, BufferUsage.Uniform));
        Device.UpdateBuffer(_outputConstants, outputBytes);

        byte[] pixels = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255];
        _texture = Device.CreateTexture(
            new TextureDesc(2, 2, TextureFormat.RGBA32, TextureColorSpace.SRGB, 1, pixels)
        );
        _sceneProgram = Device.CreateShader(
            new ShaderDesc(
                _sceneShader.VertexGlsl,
                _sceneShader.FragmentGlsl,
                _sceneShader.SpirV,
                _sceneShader.VertexEntry,
                _sceneShader.FragmentEntry,
                "yotsuba.mesh.pos3n3uv2.v1",
                "probe"
            )
        );
        CreateScenePipeline();
        _outputProgram = Device.CreateShader(
            new ShaderDesc(
                _outputShader.VertexGlsl,
                _outputShader.FragmentGlsl,
                _outputShader.SpirV,
                _outputShader.VertexEntry,
                _outputShader.FragmentEntry,
                "yotsuba.output.v1",
                "probe"
            )
        );
        _outputPipeline = Device.CreatePipelineState(
            new PipelineStateDesc(
                _outputProgram,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: false,
                depthWrite: false,
                blend: BlendMode.None,
                constantBlocks: new[] { new ConstantBlockDesc("OutputParams", 0, 16) },
                vertexLayout: VertexLayout.Position2
            )
        );
    }

    protected override void OnDisposeCore()
    {
        Device.DestroyPipelineState(_outputPipeline);
        Device.DestroyShader(_outputProgram);
        Device.DestroyPipelineState(_scenePipeline);
        Device.DestroyShader(_sceneProgram);
        Device.DestroyTexture(_texture);
        Device.DestroyTexture(_sceneColor);
        Device.DestroyBuffer(_outputConstants);
        Device.DestroyBuffer(_drawConstants);
        Device.DestroyBuffer(_camera);
        Device.DestroyBuffer(_fullscreenVertices);
        Device.DestroyBuffer(_indices);
        Device.DestroyBuffer(_vertices);
        Device.DestroyRenderTarget(_sceneTarget);
    }

    protected override void OnResize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;
        if (_sceneTarget.Id != 0 && (width != _targetWidth || height != _targetHeight))
            RecreateSceneTarget(width, height);
        _width = width;
        _height = height;
    }

    private void CreateScenePipeline()
    {
        _scenePipeline = Device.CreatePipelineState(
            new PipelineStateDesc(
                _sceneProgram,
                PrimitiveTopology.TriangleList,
                CullMode.None,
                depthTest: true,
                depthWrite: true,
                blend: BlendMode.None,
                constantBlocks: MaterialShaderLayout.CreateConstantBlocks(),
                vertexLayout: VertexLayout.Position3Normal3UV2,
                target: _sceneTarget
            )
        );
    }

    private void RecreateSceneTarget(int width, int height)
    {
        Device.DestroyPipelineState(_scenePipeline);
        Device.DestroyTexture(_sceneColor);
        Device.DestroyRenderTarget(_sceneTarget);
        _sceneTarget = Device.CreateRenderTarget(
            new RenderTargetDesc(
                width,
                height,
                TextureFormat.RGBA32,
                TextureColorSpace.Linear,
                HasDepth: true,
                SampleCount: 1
            )
        );
        _sceneColor = Device.GetRenderTargetColorTexture(_sceneTarget);
        CreateScenePipeline();
        _targetWidth = width;
        _targetHeight = height;
    }

    protected override void RecordCommands(ICommandBuffer commands, FrameContext context)
    {
        if (_width <= 0 || _height <= 0)
            return;

        var sceneBind = new BindRenderTargetCommand(_sceneTarget);
        commands.Record(in sceneBind);
        var sceneViewport = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in sceneViewport);
        var sceneClear = new ClearColorCommand(_sceneTarget, new Color(0.05f, 0.06f, 0.09f, 1f));
        commands.Record(in sceneClear);
        var sceneClearDepth = new ClearDepthCommand(_sceneTarget, 1f);
        commands.Record(in sceneClearDepth);
        var scenePipeline = new SetPipelineStateCommand(_scenePipeline);
        commands.Record(in scenePipeline);
        var sceneVertex = new BindVertexBufferCommand(
            _vertices,
            VertexLayouts.Position3Normal3UV2StrideBytes,
            VertexLayout.Position3Normal3UV2
        );
        commands.Record(in sceneVertex);
        var sceneIndex = new BindIndexBufferCommand(_indices, IndexFormat.UInt16);
        commands.Record(in sceneIndex);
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
        var sceneTexture = new BindTextureCommand(_texture, 0);
        commands.Record(in sceneTexture);
        var sceneDraw = new DrawIndexedCommand(3, 0, 0);
        commands.Record(in sceneDraw);

        var window = new RenderTargetHandle(0);
        var outputBind = new BindRenderTargetCommand(window);
        commands.Record(in outputBind);
        var outputViewport = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in outputViewport);
        var outputClear = new ClearColorCommand(window, new Color(0f, 0f, 0f, 1f));
        commands.Record(in outputClear);
        var outputPipeline = new SetPipelineStateCommand(_outputPipeline);
        commands.Record(in outputPipeline);
        var outputVertex = new BindVertexBufferCommand(
            _fullscreenVertices,
            VertexLayouts.Position2StrideBytes,
            VertexLayout.Position2
        );
        commands.Record(in outputVertex);
        var outputConstants = new SetConstantBufferCommand(_outputConstants, 0, 16, 0);
        commands.Record(in outputConstants);
        var outputTexture = new BindTextureCommand(_sceneColor, 0);
        commands.Record(in outputTexture);
        var outputDraw = new DrawCommand(3, 0);
        commands.Record(in outputDraw);
    }
}
