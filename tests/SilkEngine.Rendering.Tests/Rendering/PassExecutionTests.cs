using SilkEngine.Rendering;
using SilkEngine.Rendering.BuiltIn;
using Xunit;

using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class PassExecutionTests
{
    private sealed class ProbePass : IRenderPass
    {
        private readonly string _name;
        private readonly List<string> _trace;
        private readonly Action<PassConfigurationBuilder> _configure;

        internal ProbePass(string name, List<string> trace,
            Action<PassConfigurationBuilder>? configure = null)
        {
            _name = name;
            _trace = trace;
            _configure = configure ?? (_ => { });
        }

        public void Configure(PassConfigurationBuilder builder) => _configure(builder);
        public void Execute(RenderPassContext context) => _trace.Add(_name);
    }

    [Fact]
    public void Custom_passes_execute_in_order_index_order()
    {
        var trace = new List<string>();
        var builder = new RenderPipelineBuilder();
        builder.AddPass(new RenderPassId("app", "overlay"), 9000, new ProbePass("overlay", trace));
        builder.AddPass(new RenderPassId("app", "before"), 1000, new ProbePass("before", trace));
        CompiledPassPlan plan = builder.Build();

        plan.Record(new FrameContext(null, 1, null), new RecordingCommandBuffer(), EmptyBindings.Instance);

        Assert.Equal(new[] { "before", "overlay" }, trace);
    }

    [Fact]
    public void Replacement_executes_at_the_original_slot_only()
    {
        var trace = new List<string>();
        var id = new RenderPassId("engine", "opaque");
        var builder = new RenderPipelineBuilder();
        builder.AddPass(id, 3000, new ProbePass("original", trace));
        builder.ReplacePass(id, new ProbePass("replacement", trace));
        CompiledPassPlan plan = builder.Build();

        plan.Record(new FrameContext(null, 1, null), new RecordingCommandBuffer(), EmptyBindings.Instance);

        Assert.Equal(new[] { "replacement" }, trace);
    }

    [Fact]
    public void Replacement_without_a_consumed_parameter_fails_during_build()
    {
        var trace = new List<string>();
        var key = new FrameParameterKey<int>("engine", "visible-count");
        var producerId = new RenderPassId("engine", "producer");
        var builder = new RenderPipelineBuilder();
        builder.AddPass(producerId, 100,
            new ProbePass("producer", trace, config => config.Produces(key)));
        builder.AddPass(new RenderPassId("engine", "consumer"), 200,
            new ProbePass("consumer", trace, config => config.Consumes(key)));
        builder.ReplacePass(producerId, new ProbePass("replacement", trace));

        Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Empty(trace);
    }

    [Fact]
    public void BuiltIn_default_passes_clear_once_per_frame_without_a_scene()
    {
        var backend = new RecordingBackend();
        var pipeline = new BuiltInPipeline();
        pipeline.Initialize(backend);
        try
        {
            pipeline.Resize(64, 48);

            pipeline.RecordFrame(new FrameContext(pipeline, 1, null));
            pipeline.RecordFrame(new FrameContext(pipeline, 2, null));

            Assert.Equal(2, backend.RentCount);
            Assert.Equal(0, backend.RecycleCount);
            Assert.Equal(2, backend.Submitted.Count);
            Assert.Equal(
                new[] { (int)RenderCommandKind.SetViewport, (int)RenderCommandKind.ClearColor },
                backend.Submitted[0].Commands);
            Assert.Equal(
                new[] { (int)RenderCommandKind.ClearColor },
                backend.Submitted[1].Commands);
        }
        finally
        {
            pipeline.Dispose();
        }
    }

    [Fact]
    public void BuiltIn_registers_default_slots_and_runs_custom_passes_after_defaults()
    {
        var backend = new RecordingBackend();
        bool clearSlotOccupied = false;
        bool opaqueSlotOccupied = false;
        var pipeline = new BuiltInPipeline(builder =>
        {
            clearSlotOccupied = Rejects(() =>
                builder.AddPass(new RenderPassId("probe", "clear-slot"), 100, new MarkerPass(901)));
            opaqueSlotOccupied = Rejects(() =>
                builder.AddPass(new RenderPassId("probe", "opaque-slot"), 3000, new MarkerPass(902)));
            builder.AddPass(new RenderPassId("probe", "between"), 200, new MarkerPass(201));
        });
        pipeline.Initialize(backend);
        try
        {
            pipeline.Resize(64, 48);
            pipeline.RecordFrame(new FrameContext(pipeline, 1, null));

            Assert.True(clearSlotOccupied);
            Assert.True(opaqueSlotOccupied);
            Assert.Equal(
                new[]
                {
                    (int)RenderCommandKind.SetViewport,
                    (int)RenderCommandKind.ClearColor,
                    201,
                },
                Assert.Single(backend.Submitted).Commands);
        }
        finally
        {
            pipeline.Dispose();
        }
    }

    [Fact]
    public void BuiltIn_configure_can_replace_a_default_pass_at_its_original_slot()
    {
        var backend = new RecordingBackend();
        var pipeline = new BuiltInPipeline(builder =>
        {
            builder.ReplacePass(BuiltInPassIds.Opaque, new MarkerPass(202));
            builder.AddPass(new RenderPassId("probe", "after-opaque"), 3500, new MarkerPass(203));
        });
        pipeline.Initialize(backend);
        try
        {
            pipeline.Resize(64, 48);
            pipeline.RecordFrame(new FrameContext(pipeline, 1, null));

            Assert.Equal(
                new[]
                {
                    (int)RenderCommandKind.SetViewport,
                    (int)RenderCommandKind.ClearColor,
                    202,
                    203,
                },
                Assert.Single(backend.Submitted).Commands);
        }
        finally
        {
            pipeline.Dispose();
        }
    }

    [Fact]
    public void BuiltIn_configure_can_move_a_default_pass()
    {
        var backend = new RecordingBackend();
        var pipeline = new BuiltInPipeline(builder =>
        {
            builder.AddPass(new RenderPassId("probe", "first"), 50, new MarkerPass(201));
            builder.MovePass(BuiltInPassIds.Clear, 5000);
        });
        pipeline.Initialize(backend);
        try
        {
            pipeline.Resize(64, 48);
            pipeline.RecordFrame(new FrameContext(pipeline, 1, null));

            Assert.Equal(
                new[]
                {
                    201,
                    (int)RenderCommandKind.SetViewport,
                    (int)RenderCommandKind.ClearColor,
                },
                Assert.Single(backend.Submitted).Commands);
        }
        finally
        {
            pipeline.Dispose();
        }
    }

    [Fact]
    public void BuiltIn_configure_can_move_and_replace_the_opaque_pass()
    {
        var backend = new RecordingBackend();
        var pipeline = new BuiltInPipeline(builder =>
        {
            builder.MovePass(BuiltInPassIds.Opaque, 150);
            builder.ReplacePass(BuiltInPassIds.Opaque, new MarkerPass(202));
            builder.AddPass(new RenderPassId("probe", "after-opaque"), 200, new MarkerPass(203));
        });
        pipeline.Initialize(backend);
        try
        {
            pipeline.Resize(64, 48);
            pipeline.RecordFrame(new FrameContext(pipeline, 1, null));

            Assert.Equal(
                new[]
                {
                    (int)RenderCommandKind.SetViewport,
                    (int)RenderCommandKind.ClearColor,
                    202,
                    203,
                },
                Assert.Single(backend.Submitted).Commands);
        }
        finally
        {
            pipeline.Dispose();
        }
    }

    private static bool Rejects(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private sealed class MarkerPass(int commandId) : IRenderPass
    {
        public void Configure(PassConfigurationBuilder builder) { }
        public void Execute(RenderPassContext context) =>
            context.Commands.Record(commandId, ReadOnlySpan<byte>.Empty);
    }

    private sealed class RecordingCommandBuffer : ICommandBuffer
    {
        public int CommandsCount => 0;
        public void Record(int commandId, ReadOnlySpan<byte> payload) =>
            throw new NotSupportedException("Probe passes do not record device commands.");
    }

    private sealed class EmptyBindings : IRenderResourceTable
    {
        internal static readonly EmptyBindings Instance = new();
        public bool TryGetBinding<T>(RenderHandle handle, out T binding) where T : class, IRuntimeBinding
        { binding = null!; return false; }
        public bool TryGetBinding<T>(SilkEngine.Asset.AssetGuid assetId, out T binding) where T : class, IRuntimeBinding
        { binding = null!; return false; }
        public bool IsValid(RenderHandle handle) => false;
        public int BoundCount => 0;
        public int PendingCount => 0;
        public int FailedCount => 0;
        public bool TryTakeAdded(out RenderHandle handle) { handle = default; return false; }
        public bool TryTakeRemoved(out RenderHandle handle) { handle = default; return false; }
        public int CollectBindings<T>(List<T> destination) where T : class, IRuntimeBinding => 0;
    }

    private sealed class CapturingCommandBuffer : ICommandBuffer
    {
        internal List<int> Commands { get; } = new();
        public int CommandsCount => Commands.Count;
        public void Record(int commandId, ReadOnlySpan<byte> payload) => Commands.Add(commandId);
    }

    private sealed class RecordingBackend : IRenderBackend
    {
        private readonly FakeDevice _device = new();

        internal int RentCount { get; private set; }
        internal int RecycleCount { get; private set; }
        internal List<CapturingCommandBuffer> Submitted { get; } = new();

        public string Name => "Recording backend";
        public IRenderDevice? Device => _device;
        public void Initialize() { }

        public ICommandBuffer RentCommandBuffer()
        {
            RentCount++;
            return new CapturingCommandBuffer();
        }

        public void RecycleCommandBuffer(ICommandBuffer buffer) => RecycleCount++;
        public void Submit(ICommandBuffer buffer) => Submitted.Add((CapturingCommandBuffer)buffer);
        public void ExecuteFrame(in FrameContext context) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class FakeDevice : IRenderDevice
    {
        public bool IsClosing => false;
        public (int Width, int Height) FramebufferSize => (0, 0);
        public RenderCapabilities Capabilities => default;
        public void PumpEvents() { }
        public void MakeCurrent() { }
        public void Present() { }
        public void WaitIdle() { }
        public void BindRenderTarget(RenderTargetHandle target) => throw new NotSupportedException();
        public void UnbindRenderTarget() => throw new NotSupportedException();
        public void SetViewport(int x, int y, int width, int height) => throw new NotSupportedException();
        public void SetScissor(int x, int y, int w, int h) => throw new NotSupportedException();
        public void ClearColor(Color color) => throw new NotSupportedException();
        public void ClearDepth(float depth) => throw new NotSupportedException();
        public BufferHandle CreateBuffer(in BufferDesc desc) => throw new NotSupportedException();
        public void UpdateBuffer(BufferHandle buffer, ReadOnlySpan<byte> data, int offsetBytes = 0) =>
            throw new NotSupportedException();
        public void DestroyBuffer(BufferHandle buffer) => throw new NotSupportedException();
        public void BindVertexBuffer(BufferHandle buffer, uint stride) => throw new NotSupportedException();
        public void BindIndexBuffer(BufferHandle buffer, IndexFormat format) => throw new NotSupportedException();
        public TextureHandle CreateTexture(int width, int height, ReadOnlySpan<byte> rgbaPixels) =>
            throw new NotSupportedException();
        public TextureHandle CreateTexture(in TextureDesc desc) => throw new NotSupportedException();
        public void BindTexture(uint slot, TextureHandle texture) => throw new NotSupportedException();
        public ShaderHandle CreateShader(in ShaderDesc desc) => throw new NotSupportedException();
        public PipelineStateHandle CreatePipelineState(in PipelineStateDesc desc) =>
            throw new NotSupportedException();
        public void SetPipelineState(PipelineStateHandle pipelineState) => throw new NotSupportedException();
        public void DestroyTexture(TextureHandle texture) => throw new NotSupportedException();
        public void DestroyShader(ShaderHandle shader) => throw new NotSupportedException();
        public void DestroyPipelineState(PipelineStateHandle pipelineState) =>
            throw new NotSupportedException();
        public void DrawIndexed(int indexCount, int startIndex, int baseVertex) =>
            throw new NotSupportedException();
        public void Draw(int vertexCount, int startVertex) => throw new NotSupportedException();
        public void Barrier() => throw new NotSupportedException();
        public void Dispose() { }
    }
}
