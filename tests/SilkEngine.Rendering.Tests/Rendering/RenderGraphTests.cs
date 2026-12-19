using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class RenderGraphTests
{
    private static readonly GraphResourceDescription Color =
        new(GraphResourceKind.ColorTexture, 64, 64, GraphPixelFormat.Rgba8, SampleCount: 1);
    private static readonly GraphResourceKey CameraColor = new("engine", "camera.color");

    [Fact]
    public void Transient_resource_must_be_written_before_read()
    {
        var graph = new RenderGraphBuilder();
        graph.CreateTransient(CameraColor, Color);
        var read = new RenderPassId("app", "read");
        graph.RegisterPass(read, 200);
        graph.Read(read, 200, CameraColor, Color);

        Assert.Throws<InvalidOperationException>(() => graph.Compile());
    }

    [Fact]
    public void Writer_before_reader_compiles_in_order()
    {
        var graph = new RenderGraphBuilder();
        graph.CreateTransient(CameraColor, Color);
        var writer = new RenderPassId("app", "writer");
        var reader = new RenderPassId("app", "reader");
        graph.RegisterPass(writer, 100);
        graph.RegisterPass(reader, 200);
        graph.Write(writer, 100, CameraColor, GraphLoadAction.Clear);
        graph.Read(reader, 200, CameraColor, Color);

        RenderGraphPlan plan = graph.Compile();

        Assert.Equal(new[] { writer, reader }, plan.PassOrder);
    }

    [Fact]
    public void Imported_RenderHandle_is_external_and_not_owned_by_the_graph()
    {
        var graph = new RenderGraphBuilder();
        var renderHandle = new RenderHandle(7, 1);
        graph.Import(CameraColor, renderHandle, Color);
        var pass = new RenderPassId("app", "sample");
        graph.RegisterPass(pass, 100);
        graph.Read(pass, 100, CameraColor, Color);

        RenderGraphPlan plan = graph.Compile();

        Assert.Equal(renderHandle, Assert.Single(plan.ImportedHandles));
        Assert.Empty(plan.TransientResources);
        using var scope = plan.BeginFrame(42);
        GraphResourceHandle handle = scope.GetResource(CameraColor);
        Assert.True(scope.IsValid(handle));
        Assert.True(scope.TryGetImportedHandle(CameraColor, out RenderHandle imported));
        Assert.Equal(renderHandle, imported);
        scope.Dispose();
        Assert.False(scope.IsValid(handle));
    }

    [Fact]
    public void IsValid_matches_value_identity_within_a_live_scope()
    {
        var graph = new RenderGraphBuilder();
        graph.CreateTransient(CameraColor, Color);
        var pass = new RenderPassId("app", "writer");
        graph.RegisterPass(pass, 100);
        graph.Write(pass, 100, CameraColor);
        RenderGraphPlan plan = graph.Compile();
        using RenderGraphFrameScope scope = plan.BeginFrame(42);
        GraphResourceHandle handle = scope.GetResource(CameraColor);

        Assert.True(scope.IsValid(handle));
        Assert.True(scope.IsValid(new GraphResourceHandle(handle.GraphId, handle.FrameIndex, handle.Index)));
        Assert.False(scope.IsValid(new GraphResourceHandle(handle.GraphId + 1, handle.FrameIndex, handle.Index)));
        Assert.False(scope.IsValid(new GraphResourceHandle(handle.GraphId, handle.FrameIndex + 1, handle.Index)));
        Assert.False(scope.IsValid(new GraphResourceHandle(handle.GraphId, handle.FrameIndex, handle.Index + 1)));
    }

    [Fact]
    public void Recreated_scope_for_the_same_plan_and_frame_matches_previous_handle_values()
    {
        var graph = new RenderGraphBuilder();
        graph.CreateTransient(CameraColor, Color);
        var pass = new RenderPassId("app", "writer");
        graph.RegisterPass(pass, 100);
        graph.Write(pass, 100, CameraColor);
        RenderGraphPlan plan = graph.Compile();

        GraphResourceHandle handle;
        using (RenderGraphFrameScope first = plan.BeginFrame(42))
            handle = first.GetResource(CameraColor);

        using RenderGraphFrameScope sameFrame = plan.BeginFrame(42);
        using RenderGraphFrameScope otherFrame = plan.BeginFrame(43);
        Assert.True(sameFrame.IsValid(handle));
        Assert.False(otherFrame.IsValid(handle));
    }

    [Fact]
    public void Resource_key_cannot_be_defined_twice()
    {
        var graph = new RenderGraphBuilder();
        graph.CreateTransient(CameraColor, Color);
        Assert.Throws<InvalidOperationException>(() => graph.CreateTransient(CameraColor, Color));
    }

    [Fact]
    public void Read_rejects_a_descriptor_that_does_not_match_the_resource()
    {
        var graph = new RenderGraphBuilder();
        graph.CreateTransient(CameraColor, Color);
        var writer = new RenderPassId("app", "writer");
        var reader = new RenderPassId("app", "reader");
        graph.RegisterPass(writer, 100);
        graph.RegisterPass(reader, 200);
        graph.Write(writer, 100, CameraColor);
        var wrong = new GraphResourceDescription(GraphResourceKind.DepthTexture, 64, 64,
            GraphPixelFormat.Depth32, SampleCount: 1);
        graph.Read(reader, 200, CameraColor, wrong);
        Assert.Throws<InvalidOperationException>(() => graph.Compile());
    }

    [Fact]
    public void Resource_definition_rejects_a_format_incompatible_with_its_kind()
    {
        var graph = new RenderGraphBuilder();
        var invalid = new GraphResourceDescription(GraphResourceKind.DepthTexture, 64, 64,
            GraphPixelFormat.Rgba8, SampleCount: 1);
        Assert.Throws<ArgumentException>(() => graph.CreateTransient(CameraColor, invalid));
    }

    [Fact]
    public void Pass_order_index_must_be_unique_even_without_resource_access()
    {
        var graph = new RenderGraphBuilder();
        graph.RegisterPass(new RenderPassId("app", "one"), 10);
        Assert.Throws<InvalidOperationException>(() =>
            graph.RegisterPass(new RenderPassId("app", "two"), 10));
    }
}
