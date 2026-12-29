using SilkEngine.Rendering;
using SilkEngine.Rendering.BuiltIn;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class ForwardCameraSelectionTests
{
    private static CameraCandidate At(int priority) => new(default, 60f, .1f, 100f, priority);

    [Fact]
    public void EmptyHasNoViewAndMinimumIntegerIsAValidPriority()
    {
        Assert.Equal(-1, ForwardCameraSelection.Select(Array.Empty<CameraCandidate>()));
        Assert.Equal(0, ForwardCameraSelection.Select(new[] { At(int.MinValue) }));
    }

    [Fact]
    public void EqualPriorityDoesNotReplaceFirstWinner()
    {
        Assert.Equal(1, ForwardCameraSelection.Select(new[] { At(-1), At(4), At(4), At(2) }));
    }
}
