using SilkEngine.Rendering.BuiltIn;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class ColorSpaceConversionTests
{
    [Fact]
    public void Srgb_endpoints_and_midpoint_convert_to_linear()
    {
        Assert.Equal(0f, ColorSpaceConversion.SrgbToLinear(new Color(0f, 0f, 0f, 0.5f)).R);
        Color middle = ColorSpaceConversion.SrgbToLinear(new Color(0.5f, 0.5f, 0.5f, 0.5f));
        Assert.InRange(middle.R, 0.214f, 0.215f);
        Assert.Equal(0.5f, middle.A);
        Assert.Equal(1f, ColorSpaceConversion.SrgbToLinear(new Color(1f, 1f, 1f, 1f)).R);
    }
}
