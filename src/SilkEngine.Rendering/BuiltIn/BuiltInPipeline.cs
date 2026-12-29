using System.Runtime.InteropServices;
using SilkEngine.Asset;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering.BuiltIn;

// Prototype target ids: an implementation detail of the built-in pipeline, not a public contract.
internal static class BuiltInRenderTargets
{
    // Used directly as the GL framebuffer name, so 0 is the default framebuffer.
    internal const uint Window = 0;
}

internal sealed class BuiltInFrameState
{
    internal int Width;
    internal int Height;
    internal RenderTargetHandle SceneTarget;
}

internal sealed record BuiltInPassServices(IRenderDevice Device, IRenderResourceTable Assets);

/// <summary>
/// Built-in scene pipeline: owns pass orchestration and frame graph execution. Passes own their resources and record
/// their own work; a frame without a valid camera still clears and presents.
/// </summary>
public sealed class BuiltInPipeline : RenderPipelineBase
{
    private readonly BuiltInFrameState _frame = new();
    private IRenderResourceTable _bindings = null!;
    private RenderGraphRenderTargetPool? _graphTargets;
    private readonly Action<RenderPipelineBuilder>? _configurePasses;
    private CompiledPassPlan? _passPlan;

    internal Action<IRenderDevice, RenderTargetHandle, int, int, ulong>? AfterRecord;

    public override string Name => "Built-In Pipeline";

    /// <summary>Creates the built-in pipeline; <paramref name="configurePasses"/> runs once during initialization and may edit optional passes.</summary>
    public BuiltInPipeline(Action<RenderPipelineBuilder>? configurePasses = null) =>
        _configurePasses = configurePasses;

    /// <inheritdoc />
    public void DeclareInputs(FrameInputRegistration inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        inputs.Require<CameraCandidate>(Name);
        inputs.Require<MeshFrameRecord>(Name);
        inputs.Require<MaterialFrameRecord>(Name);
    }

    protected override void OnInitializeCore()
    {
        IRenderDevice device =
            Backend.Device
            ?? throw new InvalidOperationException($"{Name}: the backend has no device.");
        _bindings =
            Backend.Assets
            ?? throw new InvalidOperationException($"{Name}: backend has no asset bindings.");
        _graphTargets = new RenderGraphRenderTargetPool(device);
        var services = new BuiltInPassServices(device, _bindings);

        var builder = new RenderPipelineBuilder();
        builder.AddPass(BuiltInPassIds.Clear, 100, new ClearPass(_frame));
        builder.AddPass(BuiltInPassIds.Opaque, 3000, new OpaquePass(services, _frame));
        builder.AddPass(BuiltInPassIds.Present, 10000, new PresentPass(services, _frame));
        _configurePasses?.Invoke(builder);
        _passPlan = builder.Build();
    }

    protected override void OnDisposeCore()
    {
        _passPlan?.Dispose();
        _passPlan = null;
        _graphTargets?.Dispose();
        _graphTargets = null;
    }

    protected override void OnResize(int width, int height)
    {
        _frame.Width = width;
        _frame.Height = height;

        if (Application.LogSetting.EnableRenderLog)
        {
            Log.Debug($"DEBUG pipeline resize -> {width}x{height}");
        }
    }

    protected override void RecordCommands(ICommandBuffer commands, FrameContext context)
    {
        CompiledPassPlan plan =
            _passPlan ?? throw new InvalidOperationException($"{Name} has no compiled pass plan.");
        if (_frame.Width <= 0 || _frame.Height <= 0)
            return;
        RenderGraphRenderTargetPool graphTargets =
            _graphTargets
            ?? throw new InvalidOperationException($"{Name} has no graph target pool.");
        graphTargets.BeginFrame(plan, _frame.Width, _frame.Height);
        plan.Record(in context, commands, _bindings, graphTargets);
        if (
            AfterRecord is not null
            && _frame.SceneTarget.Id != 0
            && Backend.Device is { } device
        )
            AfterRecord(device, _frame.SceneTarget, _frame.Width, _frame.Height, context.FrameIndex);
    }

    private sealed class ClearPass(BuiltInFrameState frame) : IRenderPass
    {
        private static readonly Color SceneClearColor = new(0.10f, 0.12f, 0.16f, 1f);

        public void Configure(PassConfigurationBuilder builder)
        {
            builder.CreateTransient(
                BuiltInGraphResources.SceneTarget,
                BuiltInGraphResources.SceneTargetDescription
            );
            builder.Write(BuiltInGraphResources.SceneTarget, GraphLoadAction.Clear);
        }

        public void Execute(RenderPassContext context)
        {
            ICommandBuffer commands = context.Commands;
            var viewport = new SetViewportCommand(0, 0, frame.Width, frame.Height);
            commands.Record(in viewport);
            RenderTargetHandle target = context.GetRenderTarget(BuiltInGraphResources.SceneTarget);
            frame.SceneTarget = target;
            var clearColor = new ClearColorCommand(
                target,
                ColorSpaceConversion.SrgbToLinear(SceneClearColor)
            );
            commands.Record(in clearColor);
        }
    }

    private sealed class OpaquePass(
        BuiltInPassServices services,
        BuiltInFrameState frame
    ) : IRenderPass, IDisposable
    {
        private static readonly byte[] WhitePixel = [0xFF, 0xFF, 0xFF, 0xFF];
        private readonly List<SceneDrawEntry> _sceneDraws = new();
        private readonly List<BufferHandle> _cameraBuffers = new();
        private readonly List<BufferHandle> _drawBuffers = new();
        private readonly HashSet<ShaderHandle> _reportedMissingShaders = new();
        private TextureHandle _whiteTexture;
        private bool _whiteTextureReady;
        private bool _reportedMissingCamera;
        private bool _loggedFirstDraw;

        private struct SceneDrawEntry
        {
            internal RenderItem Item;
            internal int DrawIndex;
        }

        public void Configure(PassConfigurationBuilder builder) =>
            builder.ReadWrite(
                BuiltInGraphResources.SceneTarget,
                BuiltInGraphResources.SceneTargetDescription,
                GraphLoadAction.Load
            );

        public void Execute(RenderPassContext context)
        {
            ICommandBuffer commands = context.Commands;
            RenderTargetHandle target = context.GetRenderTarget(BuiltInGraphResources.SceneTarget);
            if (frame.Width <= 0 || frame.Height <= 0)
                return;

            FrameInputs inputs = context.Frame.Inputs;
            ReadOnlySpan<MeshFrameRecord> draws = inputs.Read<MeshFrameRecord>();
            if (draws.Length == 0)
                return;

            ReadOnlySpan<CameraCandidate> cameras = inputs.Read<CameraCandidate>();
            int cameraIndex = ForwardCameraSelection.Select(cameras);
            if (cameraIndex < 0)
            {
                if (!_reportedMissingCamera)
                {
                    _reportedMissingCamera = true;
                    Log.Warning(
                        $"Built-In Pipeline: {draws.Length} mesh draw(s) have no valid camera and are skipped."
                    );
                }
                return;
            }

            _reportedMissingCamera = false;
            CameraCandidate camera = cameras[cameraIndex];
            float aspect = (float)frame.Width / frame.Height;
            Float4x4 projection = Float4x4.Perspective(
                EngineMath.Deg2Rad * camera.VerticalFovDegrees,
                aspect,
                camera.Near,
                camera.Far
            );
            Float4x4 viewProjection = camera.View * projection;

            var materials = new Dictionary<AssetHandle, MaterialFrameRecord>();
            ReadOnlySpan<MaterialFrameRecord> materialRecords = inputs.Read<MaterialFrameRecord>();
            for (int i = 0; i < materialRecords.Length; i++)
            {
                materials.TryAdd(materialRecords[i].Material, materialRecords[i]);
            }

            BuildSceneDraws(draws, in camera);
            if (!_loggedFirstDraw)
            {
                _loggedFirstDraw = true;
                Log.Info(
                    $"Built-In Opaque: {draws.Length} mesh input(s), camera #{cameraIndex}, {_sceneDraws.Count} sorted draw(s)."
                );
            }
            var clearDepth = new ClearDepthCommand(target, 1f);
            commands.Record(in clearDepth);

            for (int slot = 0; slot < _sceneDraws.Count; slot++)
            {
                MeshFrameRecord draw = draws[_sceneDraws[slot].DrawIndex];
                if (!services.Assets.TryGetBinding<IMeshResource>(draw.Mesh, out IMeshResource mesh))
                    continue;

                if (
                    !draw.Material.IsValid
                    || !materials.TryGetValue(draw.Material, out MaterialFrameRecord material)
                )
                    continue;
                if (
                    !services.Assets.TryGetBinding<IShaderResource>(
                        material.Shader,
                        out IShaderResource shaderBinding
                    )
                )
                    continue;

                ShaderHandle shaderHandle = shaderBinding.Handle;
                if (shaderHandle.Id == 0)
                {
                    if (_reportedMissingShaders.Add(shaderHandle))
                        Log.Warning(
                            $"Built-In Opaque: material {material.Material} resolved to an invalid shader handle; mesh draws are skipped."
                        );
                    continue;
                }

                TextureHandle texture = EnsureWhiteTexture();
                if (
                    material.MainTexture.IsValid
                    && services.Assets.TryGetBinding<ITextureResource>(
                        material.MainTexture,
                        out ITextureResource textureBinding
                    )
                )
                    texture = textureBinding.Handle;

                Color tint = ColorSpaceConversion.SrgbToLinear(material.BaseColor);
                var cameraConstants = new CameraFrameConstants(viewProjection);
                byte[] cameraBytes = new byte[CameraFrameConstants.SizeBytes];
                MemoryMarshal.Write(cameraBytes, in cameraConstants);
                BufferHandle cameraBuffer = EnsureBuffer(_cameraBuffers, slot, cameraBytes.Length);
                services.Device.UpdateBuffer(cameraBuffer, cameraBytes);
                var drawConstants = new MeshDrawConstants(draw.World, tint);
                byte[] drawBytes = new byte[MeshDrawConstants.SizeBytes];
                MemoryMarshal.Write(drawBytes, in drawConstants);
                BufferHandle drawBuffer = EnsureBuffer(_drawBuffers, slot, drawBytes.Length);
                services.Device.UpdateBuffer(drawBuffer, drawBytes);

                var pipeline = new SetPipelineStateCommand(
                    shaderBinding.GetPipelineState(services.Device, target)
                );
                commands.Record(in pipeline);
                var vertex = new BindVertexBufferCommand(
                    mesh.VertexBuffer,
                    (uint)mesh.VertexStride,
                    VertexLayout.Position3Normal3UV2
                );
                commands.Record(in vertex);
                var index = new BindIndexBufferCommand(mesh.IndexBuffer, mesh.IndexFormat);
                commands.Record(in index);
                var cameraCommand = new SetConstantBufferCommand(
                    cameraBuffer,
                    0,
                    CameraFrameConstants.SizeBytes,
                    ShaderConstantBindings.Frame
                );
                commands.Record(in cameraCommand);
                var drawCommand = new SetConstantBufferCommand(
                    drawBuffer,
                    0,
                    MeshDrawConstants.SizeBytes,
                    ShaderConstantBindings.Draw
                );
                commands.Record(in drawCommand);
                var textureCommand = new BindTextureCommand(texture, 0);
                commands.Record(in textureCommand);
                var indexed = new DrawIndexedCommand(mesh.IndexCount, 0, 0);
                commands.Record(in indexed);
            }
        }

        private void BuildSceneDraws(ReadOnlySpan<MeshFrameRecord> draws, in CameraCandidate camera)
        {
            _sceneDraws.Clear();
            float depthRange = camera.Far - camera.Near;
            for (int i = 0; i < draws.Length; i++)
            {
                Vector3 worldOrigin = draws[i].World.TransformPoint(Vector3.Zero);
                float viewDepth = camera.View.TransformPoint(worldOrigin).Z;
                float depth01 = EngineMath.Clamp01((viewDepth - camera.Near) / depthRange);
                _sceneDraws.Add(
                    new SceneDrawEntry
                    {
                        Item = RenderItem.Opaque(
                            (ushort)RenderQueueGroup.Geometry,
                            depth01,
                            default,
                            default
                        ),
                        DrawIndex = i,
                    }
                );
            }
            _sceneDraws.Sort(static (left, right) => left.Item.CompareTo(right.Item));
        }

        private BufferHandle EnsureBuffer(List<BufferHandle> buffers, int index, int size)
        {
            while (buffers.Count <= index)
            {
                buffers.Add(services.Device.CreateBuffer(new BufferDesc(size, BufferUsage.Uniform)));
            }
            return buffers[index];
        }

        private TextureHandle EnsureWhiteTexture()
        {
            if (!_whiteTextureReady)
            {
                _whiteTexture = services.Device.CreateTexture(1, 1, WhitePixel);
                _whiteTextureReady = true;
            }
            return _whiteTexture;
        }

        public void Dispose()
        {
            foreach (BufferHandle buffer in _drawBuffers)
            {
                services.Device.DestroyBuffer(buffer);
            }
            _drawBuffers.Clear();
            foreach (BufferHandle buffer in _cameraBuffers)
            {
                services.Device.DestroyBuffer(buffer);
            }
            _cameraBuffers.Clear();
            if (_whiteTextureReady)
            {
                _whiteTextureReady = false;
                services.Device.DestroyTexture(_whiteTexture);
            }
            _reportedMissingShaders.Clear();
        }
    }

    private sealed class PresentPass(BuiltInPassServices services, BuiltInFrameState frame)
        : IRenderPass,
            IDisposable
    {
        private GraphResourceKey _source;
        private SrgbPresentProgram? _program;

        public void Configure(PassConfigurationBuilder builder) =>
            _source = builder.ReadLatestColor();

        public void Execute(RenderPassContext context)
        {
            ICommandBuffer commands = context.Commands;
            var bindTarget = new BindRenderTargetCommand(
                new RenderTargetHandle(BuiltInRenderTargets.Window)
            );
            commands.Record(in bindTarget);
            var viewport = new SetViewportCommand(0, 0, frame.Width, frame.Height);
            commands.Record(in viewport);
            SrgbPresentProgram program =
                _program ??= SrgbPresentProgram.Create(services.Device);
            program.Record(commands, context.GetTexture(_source));
        }

        public void Dispose()
        {
            _program?.Dispose();
            _program = null;
        }
    }
}
