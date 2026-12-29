using SilkEngine.Rendering;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class FrameInputTests
{
    private readonly record struct Fog(float Density);

    [Fact]
    public void FramesCanContainZeroOrManyProjectRecords()
    {
        var source = new List<Fog>();
        var layout = new FrameInputLayout();
        layout.Register<Fog>(output => output.AddRange(source));
        layout.Require<Fog>("FogPass");
        Assert.True(layout.Capture().Read<Fog>().IsEmpty);
        source.Add(new Fog(.25f));
        Assert.Equal(.25f, layout.Capture().Read<Fog>()[0].Density);
    }

    [Fact]
    public void RequiredInputWithoutProducerIdentifiesConsumer()
    {
        var layout = new FrameInputLayout();
        var error = Assert.Throws<InvalidOperationException>(() => layout.Require<Fog>("FogPass"));
        Assert.Contains("FogPass", error.Message);
        Assert.Contains(nameof(Fog), error.Message);
    }
}
