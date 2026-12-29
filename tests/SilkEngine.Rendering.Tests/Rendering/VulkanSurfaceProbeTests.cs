using SilkEngine.Rendering.Vulkan;
using Xunit;

namespace SilkEngine.Rendering.Tests.Rendering;

public sealed class VulkanSurfaceProbeTests
{
    [Fact]
    public void Real_window_surface_has_a_presenting_device_and_formats()
    {
        IReadOnlyList<VulkanSurfaceDeviceInfo> devices = VulkanSurfaceProbe.Probe();

        Assert.NotEmpty(devices);
        Assert.Contains(
            devices,
            device =>
                device.FormatCount > 0
                && device.PresentModeCount > 0
                && device.MinImageCount > 0
                && device.CurrentExtent.Width > 0
                && device.CurrentExtent.Height > 0
                && device.CombinedGraphicsAndPresent
                && device.LogicalDeviceCreated
                && device.SwapchainImageCount > 0
                && device.ImageViewCreated
                && device.RenderPassFramebufferCreated
                && device.CommandBufferCreated
                && device.ImageAcquired
                && device.FramePresented
                && device.AcquiredImageIndex < (uint)device.SwapchainImageCount
                && (device.SupportedUsageFlags & (uint)Silk.NET.Vulkan.ImageUsageFlags.ColorAttachmentBit) != 0
                && device.FirstPresentMode == Silk.NET.Vulkan.PresentModeKHR.FifoKhr
                && device.UsedImageCount >= device.MinImageCount
                && (device.MaxImageCount == 0 || device.UsedImageCount <= device.MaxImageCount)
                && (uint)device.SwapchainImageCount >= device.UsedImageCount
                && device.FirstColorSpace == Silk.NET.Vulkan.ColorSpaceKHR.SpaceSrgbNonlinearKhr
                && device.FirstFormat is Silk.NET.Vulkan.Format.B8G8R8A8Srgb or Silk.NET.Vulkan.Format.R8G8B8A8Srgb
                && device.TransferClearSupported
                && device.ClearRecorded
                && !string.IsNullOrWhiteSpace(device.Name)
        );
    }

    [Fact]
    public void Probe_can_run_twice()
    {
        Assert.NotEmpty(VulkanSurfaceProbe.Probe());
        Assert.NotEmpty(VulkanSurfaceProbe.Probe());
    }
}
