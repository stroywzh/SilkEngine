using SilkEngine.Asset;
using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class RenderGraphRenderTargetPoolTests
{
    private static readonly GraphResourceKey TargetKey = new("test", "scene.target");
    private static readonly GraphResourceDescription TargetDescription = new(
        GraphResourceKind.RenderTarget,
        0,
        0,
        GraphPixelFormat.Rgba8,
        1
    );

    [Fact]
    public void Transient_render_target_is_materialized_at_drawable_size_and_reused()
    {
        CompiledPassPlan plan = BuildPlanWithTarget();
        var device = new TargetDevice();
        var pool = new RenderGraphRenderTargetPool(device);
        try
        {
            pool.BeginFrame(plan, 64, 48);
            RenderTargetHandle first = pool.GetRenderTarget(TargetKey);

            Assert.Single(device.Created);
            Assert.Equal(64, device.Created[0].Width);
            Assert.Equal(48, device.Created[0].Height);
            Assert.Equal(TextureFormat.RGBA32, device.Created[0].ColorFormat);
            Assert.Equal(TextureColorSpace.Linear, device.Created[0].ColorSpace);
            Assert.True(device.Created[0].HasDepth);
            Assert.Equal(1, device.Created[0].SampleCount);
            Assert.NotEqual(default, pool.GetTexture(TargetKey));

            pool.BeginFrame(plan, 64, 48);
            Assert.Equal(first, pool.GetRenderTarget(TargetKey));
            Assert.Single(device.Created);
        }
        finally
        {
            pool.Dispose();
        }
    }

    [Fact]
    public void Changing_drawable_size_recreates_and_old_target_is_destroyed()
    {
        CompiledPassPlan plan = BuildPlanWithTarget();
        var device = new TargetDevice();
        var pool = new RenderGraphRenderTargetPool(device);
        try
        {
            pool.BeginFrame(plan, 64, 48);
            RenderTargetHandle first = pool.GetRenderTarget(TargetKey);
            TextureHandle firstTexture = pool.GetTexture(TargetKey);

            pool.BeginFrame(plan, 80, 60);
            RenderTargetHandle second = pool.GetRenderTarget(TargetKey);
            TextureHandle secondTexture = pool.GetTexture(TargetKey);

            Assert.NotEqual(first, second);
            Assert.NotEqual(firstTexture, secondTexture);
            Assert.Equal(2, device.Created.Count);
            Assert.Equal(new[] { first }, device.Destroyed);
            Assert.Equal(80, device.Created[1].Width);
            Assert.Equal(60, device.Created[1].Height);

            pool.Dispose();
            Assert.Equal(new[] { first, second }, device.Destroyed);
        }
        finally
        {
            pool.Dispose();
        }
    }

    private static CompiledPassPlan BuildPlanWithTarget()
    {
        var builder = new RenderPipelineBuilder();
        builder.AddPass(
            new RenderPassId("test", "clear"),
            100,
            new ProbePass(builder =>
            {
                builder.CreateTransient(TargetKey, TargetDescription);
                builder.Write(TargetKey, GraphLoadAction.Clear);
            })
        );
        return builder.Build();
    }

    private sealed class ProbePass(Action<PassConfigurationBuilder> configure) : IRenderPass
    {
        public void Configure(PassConfigurationBuilder builder) => configure(builder);
        public void Execute(RenderPassContext context) { }
    }

    private sealed class TargetDevice : TestDevice
    {
        internal List<RenderTargetDesc> Created { get; } = new();
        internal List<RenderTargetHandle> Destroyed { get; } = new();

        public override RenderTargetHandle CreateRenderTarget(in RenderTargetDesc desc)
        {
            Created.Add(desc);
            return base.CreateRenderTarget(in desc);
        }

        public override void DestroyRenderTarget(RenderTargetHandle target) =>
            Destroyed.Add(target);
    }
}
