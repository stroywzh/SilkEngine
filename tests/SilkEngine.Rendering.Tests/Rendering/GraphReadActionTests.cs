using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class GraphReadActionTests
{
    [Theory]
    [InlineData(GraphLoadAction.Clear)]
    [InlineData(GraphLoadAction.DontCare)]
    public void Read_cannot_initialize_its_own_input(GraphLoadAction action)
    {
        var graph = new RenderGraphBuilder();
        var key = new GraphResourceKey("project", "color");
        var output = new RenderPassId("project", "output");
        var desc = new GraphResourceDescription(
            GraphResourceKind.ColorTexture,
            32,
            32,
            GraphPixelFormat.Rgba8
        );
        graph.RegisterPass(output, 20);
        graph.CreateTransient(key, desc);
        graph.DeclareAccess(output, 20, key, GraphAccess.Read, desc, action);

        var failure = Assert.Throws<InvalidOperationException>(() => graph.Compile());
        Assert.Contains("project/output", failure.Message);
        Assert.Contains("project/color", failure.Message);
        Assert.Contains(action.ToString(), failure.Message);
    }
}
