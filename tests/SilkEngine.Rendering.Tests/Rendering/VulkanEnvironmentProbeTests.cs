using SilkEngine.Rendering.Vulkan;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class VulkanEnvironmentProbeTests
{
    [Fact]
    public void Real_vulkan_device_has_a_graphics_queue()
    {
        IReadOnlyList<VulkanDeviceInfo> devices = VulkanEnvironmentProbe.Probe();

        Assert.NotEmpty(devices);
        Assert.Contains(
            devices,
            device => device.QueueFamilies.Any(family => family.Graphics && family.QueueCount > 0)
        );
    }

    [Fact]
    public void Instance_probe_can_run_twice()
    {
        Assert.NotEmpty(VulkanEnvironmentProbe.Probe());
        Assert.NotEmpty(VulkanEnvironmentProbe.Probe());
    }
}
