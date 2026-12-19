using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering.BuiltIn;

// Prototype target ids: an implementation detail of the built-in pipeline, not a public contract.
internal static class BuiltInRenderTargets
{
    // Used directly as the GL framebuffer name, so 0 is the default framebuffer.
    internal const uint Window = 0;
}

/// <summary>
/// Built-in scene pipeline: draws the captured mesh instances with the snapshot's camera. A material whose shader
/// program is ready uses the material shader, and the default material or an unready material falls back to the
/// built-in unlit program. A frame without a scene snapshot only clears to the scene clear color; the legacy 2D
/// demo lives in <see cref="LegacyDemoPipeline"/> and is not initialized here.
/// </summary>
public sealed class BuiltInPipeline : RenderPipelineBase
{
    // Shared white texture for material shaders drawn without a resolvable main texture (untextured or not ready).
    private static readonly byte[] WhitePixel = [0xFF, 0xFF, 0xFF, 0xFF];
    // Display-space color; converted to linear before clearing the linear scene target.
    private static readonly Color SceneClearColor = new(0.10f, 0.12f, 0.16f, 1f);

    private int _width;
    private int _height;
    private bool _fullViewport;
    private UnlitMeshProgram? _unlitMesh;
    private SrgbPresentProgram? _presentProgram;
    private TextureHandle _whiteTexture;
    private bool _whiteTextureReady;
    private bool _reportedMissingCamera;
    private readonly RenderAssetBindingTable _bindings = BuiltInRenderAssets.CreateBindingTable();
    private RenderGraphRenderTargetPool? _graphTargets;
    private readonly Action<RenderPipelineBuilder>? _configurePasses;
    private CompiledPassPlan? _passPlan;

    // Reused every frame so collecting and sorting do not allocate.
    private readonly List<SceneDrawEntry> _sceneDraws = new();

    // One scene draw to record: the render item supplies the sort key, the index points into the frame snapshot.
    private struct SceneDrawEntry
    {
        internal RenderItem Item;
        internal int DrawIndex;
    }

    public override string Name => "Built-In Pipeline";

    /// <summary>Creates the built-in pipeline; <paramref name="configurePasses"/> runs once during initialization after the default passes are registered and may add passes, replace or move registered passes, or remove optional passes. The default passes are required and cannot be removed.</summary>
    public BuiltInPipeline(Action<RenderPipelineBuilder>? configurePasses = null) =>
        _configurePasses = configurePasses;

    // Resources are resolved through the table; the pipeline holds no asset objects.
    private IRenderResourceTable Table => _bindings;

    protected override void OnInitializeCore()
    {
        IRenderDevice device =
            Backend.Device
            ?? throw new InvalidOperationException($"{Name}: the backend has no device.");

        _unlitMesh = UnlitMeshProgram.Create(device);
        _presentProgram = SrgbPresentProgram.Create(device);
        _whiteTexture = device.CreateTexture(1, 1, WhitePixel);
        _whiteTextureReady = true;
        _graphTargets = new RenderGraphRenderTargetPool(device);

        var builder = new RenderPipelineBuilder();
        builder.AddPass(BuiltInPassIds.Clear, 100, new ClearPass(this));
        builder.AddPass(BuiltInPassIds.Opaque, 3000, new OpaquePass(this));
        builder.AddPass(BuiltInPassIds.Present, 10000, new PresentPass(this));
        _configurePasses?.Invoke(builder);
        _passPlan = builder.Build();
    }

    protected override void OnDisposeCore()
    {
        if (Backend.Device is not { } device)
            return;

        _bindings.Dispose(device);
        _presentProgram?.Dispose();
        _presentProgram = null;
        _graphTargets?.Dispose();
        _graphTargets = null;

        if (_unlitMesh is not null)
        {
            _unlitMesh.Dispose();
            _unlitMesh = null;
        }

        if (_whiteTextureReady)
        {
            _whiteTextureReady = false;
            device.DestroyTexture(_whiteTexture);
        }
    }

    protected override void OnResize(int width, int height)
    {
        _width = width;
        _height = height;
        _fullViewport = false; // Size changed; the previous full-screen viewport no longer matches the framebuffer.

        if (Application.LogSetting.EnableRenderLog)
        {
            Log.Debug($"DEBUG pipeline resize -> {width}x{height}");
        }
    }

    protected override void RecordCommands(ICommandBuffer commands, FrameContext context)
    {
        CompiledPassPlan plan = _passPlan
            ?? throw new InvalidOperationException($"{Name} has no compiled pass plan.");
        if (_width <= 0 || _height <= 0)
            return;
        RenderGraphRenderTargetPool graphTargets =
            _graphTargets
            ?? throw new InvalidOperationException($"{Name} has no graph target pool.");
        graphTargets.BeginFrame(plan, _width, _height);
        _bindings.Drain(Device);
        plan.Record(in context, commands, _bindings, graphTargets);
    }

    private void RecordClear(RenderPassContext context)
    {
        ICommandBuffer commands = context.Commands;
        EnsureFullViewport(commands);
        RenderTargetHandle target = context.GetRenderTarget(BuiltInGraphResources.SceneTarget);
        var clearColor = new ClearColorCommand(
            target,
            ColorSpaceConversion.SrgbToLinear(SceneClearColor)
        );
        commands.Record(in clearColor);
    }

    private void RecordOpaque(RenderPassContext context)
    {
        FrameContext frame = context.Frame;
        if (frame.Scene is { } scene)
        {
            RenderTargetHandle target = context.GetRenderTarget(
                BuiltInGraphResources.SceneTarget
            );
            RecordScene(context.Commands, in scene, in frame, target);
        }
    }

    // Scene path: the snapshot is the only source of camera and draw items; meshes without a live binding are skipped.
    private void RecordScene(
        ICommandBuffer commands,
        in SceneFrameSnapshot scene,
        in FrameContext context,
        RenderTargetHandle target
    )
    {
        if (_unlitMesh is null || _width <= 0 || _height <= 0)
            return;

        ReadOnlySpan<SceneMeshDraw> draws = scene.Draws.Span;
        if (draws.Length == 0)
            return;

        SceneCameraSnapshot camera = scene.Camera;
        if (!camera.IsValid)
        {
            if (!_reportedMissingCamera)
            {
                _reportedMissingCamera = true;
                Log.Warning(
                    $"{Name}: {draws.Length} mesh draw(s) in the scene snapshot have no valid camera and are skipped."
                );
            }

            return;
        }

        _reportedMissingCamera = false;

        float aspect = (float)_width / _height;
        Float4x4 projection = Float4x4.Perspective(
            EngineMath.Deg2Rad * camera.FieldOfViewDegrees,
            aspect,
            camera.NearPlane,
            camera.FarPlane
        );
        Float4x4 viewProjection = camera.View * projection;

        BuildSceneDraws(draws, in camera);

        _unlitMesh.BeginFrame(commands, context.FrameIndex, in viewProjection);
        try
        {
            // Start the 3D pass from the far plane.
            var clearDepth = new ClearDepthCommand(target, 1f);
            commands.Record(in clearDepth);

            for (int i = 0; i < _sceneDraws.Count; i++)
            {
                int drawIndex = _sceneDraws[i].DrawIndex;
                SceneMeshDraw draw = draws[drawIndex];

                // A mesh whose binding is not uploaded yet is skipped until a later frame.
                if (!Table.TryGetBinding<IMeshBinding>(draw.Mesh, out IMeshBinding mesh))
                    continue;

                RecordMeshDraw(_unlitMesh, commands, mesh, in draw);
            }
        }
        finally
        {
            _unlitMesh.EndFrame();
        }
    }

    // Material resolution: a valid material with a live shader binding draws through the material shader with its
    // base color as tint; the built-in default material, or a material whose shader is not ready (pending or failed),
    // draws through the built-in unlit program. A missing main texture binding uses the shared white texture.
    private void RecordMeshDraw(
        UnlitMeshProgram program,
        ICommandBuffer commands,
        IMeshBinding mesh,
        in SceneMeshDraw draw
    )
    {
        SceneMaterialSnapshot material = draw.Material;
        Color tint = ColorSpaceConversion.SrgbToLinear(material.BaseColor);
        if (
            material.IsValid
            && Table.TryGetBinding<IShaderBinding>(material.Shader, out IShaderBinding shader)
        )
        {
            TextureHandle texture = _whiteTexture;
            if (
                material.MainTexture.IsValid
                && Table.TryGetBinding<ITextureBinding>(
                    material.MainTexture,
                    out ITextureBinding textureBinding
                )
            )
                texture = textureBinding.Handle;

            program.RecordMaterialDraw(
                commands,
                mesh,
                draw.World,
                tint,
                shader.PipelineState,
                texture
            );
            return;
        }

        program.RecordDraw(commands, mesh, draw.World, tint);
    }

    // Opaque items sorted by the packed render-item key. Scene draws resolve their material from the snapshot
    // (material shader when ready, otherwise the built-in unlit program), so no MaterialHandle is available for
    // the sort key and it stays at its default (id 0); the mesh handle is not part of the sort key.
    private void BuildSceneDraws(ReadOnlySpan<SceneMeshDraw> draws, in SceneCameraSnapshot camera)
    {
        _sceneDraws.Clear();
        float depthRange = camera.FarPlane - camera.NearPlane;

        for (int i = 0; i < draws.Length; i++)
        {
            SceneMeshDraw draw = draws[i];
            Vector3 worldOrigin = draw.World.TransformPoint(Vector3.Zero);
            float viewDepth = camera.View.TransformPoint(worldOrigin).Z;
            float depth01 = EngineMath.Clamp01((viewDepth - camera.NearPlane) / depthRange);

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

    private sealed class ClearPass(BuiltInPipeline owner) : IRenderPass
    {
        public void Configure(PassConfigurationBuilder builder)
        {
            builder.CreateTransient(
                BuiltInGraphResources.SceneTarget,
                BuiltInGraphResources.SceneTargetDescription
            );
            builder.Write(BuiltInGraphResources.SceneTarget, GraphLoadAction.Clear);
        }

        public void Execute(RenderPassContext context) => owner.RecordClear(context);
    }

    private sealed class OpaquePass(BuiltInPipeline owner) : IRenderPass
    {
        public void Configure(PassConfigurationBuilder builder) =>
            builder.ReadWrite(
                BuiltInGraphResources.SceneTarget,
                BuiltInGraphResources.SceneTargetDescription,
                GraphLoadAction.Load
            );

        public void Execute(RenderPassContext context) => owner.RecordOpaque(context);
    }

    private void RecordPresent(RenderPassContext context)
    {
        ICommandBuffer commands = context.Commands;
        var bindTarget = new BindRenderTargetCommand(
            new RenderTargetHandle(BuiltInRenderTargets.Window)
        );
        commands.Record(in bindTarget);
        var viewport = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in viewport);
        SrgbPresentProgram program =
            _presentProgram
            ?? throw new InvalidOperationException($"{Name} has no present program.");
        program.Record(commands, context.GetTexture(BuiltInGraphResources.SceneTarget));
    }

    private sealed class PresentPass(BuiltInPipeline owner) : IRenderPass
    {
        public void Configure(PassConfigurationBuilder builder) =>
            builder.Read(
                BuiltInGraphResources.SceneTarget,
                BuiltInGraphResources.SceneTargetDescription
            );

        public void Execute(RenderPassContext context) => owner.RecordPresent(context);
    }

    private void EnsureFullViewport(ICommandBuffer commands)
    {
        if (_fullViewport || _width <= 0 || _height <= 0)
            return;

        var command = new SetViewportCommand(0, 0, _width, _height);
        commands.Record(in command);
        _fullViewport = true;
    }
}
