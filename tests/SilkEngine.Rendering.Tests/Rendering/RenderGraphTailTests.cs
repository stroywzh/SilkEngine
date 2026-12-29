using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class RenderGraphTailTests
{
    [Fact]
    public void Latest_color_output_becomes_the_next_read_source()
    {
        var graph = new RenderGraphBuilder();
        var scene = new GraphResourceKey("builtin", "scene");
        var gray = new GraphResourceKey("project", "gray");
        var desc = new GraphResourceDescription(
            GraphResourceKind.RenderTarget,
            0,
            0,
            GraphPixelFormat.Rgba8
        );
        var clear = new RenderPassId("builtin", "clear");
        var opaque = new RenderPassId("builtin", "opaque");
        var post = new RenderPassId("project", "gray-pass");
        var present = new RenderPassId("builtin", "present");

        graph.RegisterPass(clear, 100);
        graph.CreateTransient(scene, desc);
        graph.Write(clear, 100, scene, GraphLoadAction.Clear);
        graph.RegisterPass(opaque, 3000);
        graph.ReadWrite(opaque, 3000, scene, desc);
        graph.RegisterPass(present, 10000);

        Assert.Equal(scene, graph.ReadLatestColor(present, 10000));

        graph.RegisterPass(post, 9000);
        graph.CreateTransient(gray, desc);
        graph.Write(post, 9000, gray, GraphLoadAction.Clear);
        var finalPass = new RenderPassId("builtin", "final-present");
        graph.RegisterPass(finalPass, 10001);

        Assert.Equal(gray, graph.ReadLatestColor(finalPass, 10001));
    }
}
