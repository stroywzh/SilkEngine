using SilkEngine.Rendering.Vulkan;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class SurfaceExtentPolicyTests
{
    [Fact]
    public void Variable_extent_clamps_each_axis()
    {
        var actual = SurfaceExtentPolicy.Select(
            (2048u, 5u),
            (uint.MaxValue, uint.MaxValue),
            (16u, 32u),
            (1024u, 512u)
        );
        Assert.Equal<(uint, uint)?>((1024u, 32u), actual);
    }

    [Fact]
    public void Fixed_extent_wins_over_requested_pixels()
    {
        var actual = SurfaceExtentPolicy.Select(
            (800u, 600u),
            (640u, 480u),
            (1u, 1u),
            (2048u, 2048u)
        );
        Assert.Equal<(uint, uint)?>((640u, 480u), actual);
    }

    [Fact]
    public void Zero_drawable_or_zero_fixed_surface_suspends()
    {
        Assert.Null(
            SurfaceExtentPolicy.Select((0u, 480u), (640u, 480u), (1u, 1u), (2048u, 2048u))
        );
        Assert.Null(
            SurfaceExtentPolicy.Select((640u, 480u), (0u, 0u), (1u, 1u), (2048u, 2048u))
        );
    }
}
