using System.Runtime.InteropServices;
using Silk.NET.Core;
using Silk.NET.Core.Native;
using Silk.NET.GLFW;
using Silk.NET.Maths;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using Silk.NET.Windowing;
using VkImage = Silk.NET.Vulkan.Image;
using VkSemaphore = Silk.NET.Vulkan.Semaphore;

namespace SilkEngine.Rendering.Vulkan;

internal sealed record VulkanSurfaceDeviceInfo(
    string Name,
    int PresentQueueFamily,
    int FormatCount,
    int PresentModeCount,
    Format FirstFormat,
    ColorSpaceKHR FirstColorSpace,
    PresentModeKHR FirstPresentMode,
    Extent2D CurrentExtent,
    uint MinImageCount,
    uint MaxImageCount,
    uint SupportedUsageFlags,
    bool CombinedGraphicsAndPresent
)
{
    public bool LogicalDeviceCreated { get; init; }
    public int SwapchainImageCount { get; init; }
    public bool ImageViewCreated { get; init; }
    public bool RenderPassFramebufferCreated { get; init; }
    public uint UsedImageCount { get; init; }
    public bool TransferClearSupported { get; init; }
    public bool ClearRecorded { get; init; }
    public bool CommandBufferCreated { get; init; }
    public bool ImageAcquired { get; init; }
    public uint AcquiredImageIndex { get; init; }
    public bool FramePresented { get; init; }
}

/// <summary>Creates a real window surface and reports physical devices that can present to it.</summary>
internal static unsafe class VulkanSurfaceProbe
{
    internal static IReadOnlyList<VulkanSurfaceDeviceInfo> Probe()
    {
        var options = WindowOptions.Default;
        options.API = GraphicsAPI.None;
        options.Size = new Vector2D<int>(64, 64);
        IWindow window = Window.Create(options);
        window.Initialize();
        IntPtr[] extensionNames =
        [
            Marshal.StringToHGlobalAnsi("VK_KHR_surface"),
            Marshal.StringToHGlobalAnsi("VK_KHR_win32_surface"),
        ];
        Vk? vk = null;
        Instance instance = default;
        SurfaceKHR surface = default;
        KhrSurface? surfaceApi = null;
        bool instanceCreated = false;
        try
        {
            vk = Vk.GetApi();
            ApplicationInfo application = new()
            {
                SType = StructureType.ApplicationInfo,
                ApplicationVersion = Vk.MakeVersion(1, 0, 0),
                EngineVersion = Vk.MakeVersion(1, 0, 0),
                ApiVersion = Vk.MakeVersion(1, 1, 0),
            };
            IntPtr* names = stackalloc IntPtr[extensionNames.Length];
            for (int i = 0; i < extensionNames.Length; i++)
                names[i] = extensionNames[i];
            InstanceCreateInfo createInfo = new()
            {
                SType = StructureType.InstanceCreateInfo,
                PApplicationInfo = &application,
                EnabledExtensionCount = (uint)extensionNames.Length,
                PpEnabledExtensionNames = (byte**)names,
            };
            Result result = vk.CreateInstance(in createInfo, null, out instance);
            if (result != Result.Success)
                throw new RenderDeviceException(
                    $"Vulkan instance creation for window surface failed: {result}."
                );
            instanceCreated = true;

            var glfw = Glfw.GetApi();
            VkNonDispatchableHandle surfaceHandle;
            int surfaceResult = glfw.CreateWindowSurface(
                new VkHandle(instance.Handle),
                (WindowHandle*)window.Handle,
                null,
                &surfaceHandle
            );
            if (surfaceResult != 0)
                throw new RenderDeviceException(
                    $"GLFW Vulkan window surface creation failed: {surfaceResult}."
                );
            surface = new SurfaceKHR((ulong?)surfaceHandle.Handle);
            if (!vk.TryGetInstanceExtension(instance, out KhrSurface api))
                throw new RenderDeviceException("VK_KHR_surface entry points are unavailable.");
            surfaceApi = api;

            uint deviceCount = 0;
            vk.EnumeratePhysicalDevices(instance, ref deviceCount, null);
            PhysicalDevice[] devices = new PhysicalDevice[deviceCount];
            fixed (PhysicalDevice* devicePointer = devices)
                vk.EnumeratePhysicalDevices(instance, ref deviceCount, devicePointer);

            var output = new List<VulkanSurfaceDeviceInfo>((int)deviceCount);
            PhysicalDevice selectedDevice = default;
            uint selectedQueueFamily = 0;
            bool hasSelectedDevice = false;
            SurfaceCapabilitiesKHR selectedCapabilities = default;
            SurfaceFormatKHR selectedFormat = default;
            PresentModeKHR selectedMode = default;
            (uint W, uint H)? selectedExtent = null;
            foreach (PhysicalDevice device in devices)
            {
                vk.GetPhysicalDeviceProperties(device, out PhysicalDeviceProperties properties);
                uint familyCount = 0;
                vk.GetPhysicalDeviceQueueFamilyProperties(device, ref familyCount, null);
                QueueFamilyProperties[] families = new QueueFamilyProperties[familyCount];
                fixed (QueueFamilyProperties* familyPointer = families)
                    vk.GetPhysicalDeviceQueueFamilyProperties(
                        device,
                        ref familyCount,
                        familyPointer
                    );

                int presentFamily = -1;
                for (uint family = 0; family < familyCount; family++)
                {
                    surfaceApi.GetPhysicalDeviceSurfaceSupport(
                        device,
                        family,
                        surface,
                        out Bool32 supported
                    );
                    if (
                        supported
                        && families[family].QueueCount > 0
                        && families[family].QueueFlags.HasFlag(QueueFlags.GraphicsBit)
                    )
                    {
                        presentFamily = (int)family;
                        break;
                    }
                }
                if (presentFamily < 0)
                    continue;
                if (!hasSelectedDevice)
                {
                    selectedDevice = device;
                    selectedQueueFamily = (uint)presentFamily;
                    hasSelectedDevice = true;
                }

                uint formatCount = 0;
                surfaceApi.GetPhysicalDeviceSurfaceFormats(device, surface, ref formatCount, null);
                SurfaceFormatKHR[] formats = new SurfaceFormatKHR[formatCount];
                fixed (SurfaceFormatKHR* formatPointer = formats)
                    surfaceApi.GetPhysicalDeviceSurfaceFormats(
                        device,
                        surface,
                        ref formatCount,
                        formatPointer
                    );
                SurfaceFormatKHR chosenFormat = formats[0];
                foreach (SurfaceFormatKHR candidate in formats)
                {
                    if (
                        candidate.ColorSpace == ColorSpaceKHR.SpaceSrgbNonlinearKhr
                        && candidate.Format is Format.B8G8R8A8Srgb or Format.R8G8B8A8Srgb
                    )
                    {
                        chosenFormat = candidate;
                        break;
                    }
                }
                uint modeCount = 0;
                surfaceApi.GetPhysicalDeviceSurfacePresentModes(
                    device,
                    surface,
                    ref modeCount,
                    null
                );
                PresentModeKHR[] modes = new PresentModeKHR[modeCount];
                fixed (PresentModeKHR* modePointer = modes)
                    surfaceApi.GetPhysicalDeviceSurfacePresentModes(
                        device,
                        surface,
                        ref modeCount,
                        modePointer
                    );
                SurfaceCapabilitiesKHR capabilities;
                Result capabilityResult = surfaceApi.GetPhysicalDeviceSurfaceCapabilities(
                    device,
                    surface,
                    out capabilities
                );
                if (capabilityResult != Result.Success)
                    throw new RenderDeviceException(
                        $"Vulkan surface capability query failed: {capabilityResult}."
                    );
                if (selectedDevice.Handle == device.Handle)
                {
                    selectedCapabilities = capabilities;
                    selectedFormat = chosenFormat;
                    selectedMode = modes.Contains(PresentModeKHR.FifoKhr)
                        ? PresentModeKHR.FifoKhr
                        : modes[0];
                    selectedExtent = SurfaceExtentPolicy.Select(
                        (64u, 64u),
                        (capabilities.CurrentExtent.Width, capabilities.CurrentExtent.Height),
                        (capabilities.MinImageExtent.Width, capabilities.MinImageExtent.Height),
                        (capabilities.MaxImageExtent.Width, capabilities.MaxImageExtent.Height)
                    );
                }
                output.Add(
                    new VulkanSurfaceDeviceInfo(
                        Marshal.PtrToStringUTF8((nint)properties.DeviceName) ?? string.Empty,
                        presentFamily,
                        (int)formatCount,
                        (int)modeCount,
                        chosenFormat.Format,
                        chosenFormat.ColorSpace,
                        modes.Contains(PresentModeKHR.FifoKhr)
                            ? PresentModeKHR.FifoKhr
                            : (modes.Length > 0 ? modes[0] : PresentModeKHR.FifoKhr),
                        capabilities.CurrentExtent,
                        capabilities.MinImageCount,
                        capabilities.MaxImageCount,
                        (uint)capabilities.SupportedUsageFlags,
                        true
                    )
                );
            }
            if (hasSelectedDevice)
            {
                IntPtr swapchainExtensionName = Marshal.StringToHGlobalAnsi("VK_KHR_swapchain");
                float priority = 1f;
                DeviceQueueCreateInfo queueCreateInfo = new()
                {
                    SType = StructureType.DeviceQueueCreateInfo,
                    QueueFamilyIndex = selectedQueueFamily,
                    QueueCount = 1,
                    PQueuePriorities = &priority,
                };
                IntPtr* deviceExtensionNames = stackalloc IntPtr[1];
                deviceExtensionNames[0] = swapchainExtensionName;
                DeviceCreateInfo deviceCreateInfo = new()
                {
                    SType = StructureType.DeviceCreateInfo,
                    QueueCreateInfoCount = 1,
                    PQueueCreateInfos = &queueCreateInfo,
                    EnabledExtensionCount = 1,
                    PpEnabledExtensionNames = (byte**)deviceExtensionNames,
                };
                try
                {
                    Result deviceResult = vk.CreateDevice(
                        selectedDevice,
                        in deviceCreateInfo,
                        null,
                        out Device logicalDevice
                    );
                    if (deviceResult != Result.Success)
                        throw new RenderDeviceException(
                            $"Vulkan logical device creation failed: {deviceResult}."
                        );
                    vk.GetDeviceQueue(logicalDevice, selectedQueueFamily, 0, out Queue queue);
                    try
                    {
                        if (
                            !vk.TryGetDeviceExtension(
                                instance,
                                logicalDevice,
                                out KhrSwapchain swapchainApi
                            )
                        )
                            throw new RenderDeviceException(
                                "VK_KHR_swapchain entry points are unavailable."
                            );
                        uint imageCount = selectedCapabilities.MinImageCount + 1;
                        if (
                            selectedCapabilities.MaxImageCount > 0
                            && imageCount > selectedCapabilities.MaxImageCount
                        )
                            imageCount = selectedCapabilities.MaxImageCount;
                        (uint W, uint H)? extentChoice = selectedExtent;
                        if (extentChoice is null)
                            throw new RenderDeviceException(
                                "Vulkan surface has no drawable extent at the current window size."
                            );
                        Extent2D extent = new(extentChoice.Value.W, extentChoice.Value.H);
                        ImageUsageFlags swapchainUsage = ImageUsageFlags.ColorAttachmentBit;
                        bool transferClearSupported =
                            selectedCapabilities.SupportedUsageFlags.HasFlag(
                                ImageUsageFlags.TransferDstBit
                            );
                        if (transferClearSupported)
                            swapchainUsage |= ImageUsageFlags.TransferDstBit;
                        SwapchainCreateInfoKHR swapchainCreateInfo = new()
                        {
                            SType = StructureType.SwapchainCreateInfoKhr,
                            Surface = surface,
                            MinImageCount = imageCount,
                            ImageFormat = selectedFormat.Format,
                            ImageColorSpace = selectedFormat.ColorSpace,
                            ImageExtent = extent,
                            ImageArrayLayers = 1,
                            ImageUsage = swapchainUsage,
                            ImageSharingMode = SharingMode.Exclusive,
                            PreTransform = selectedCapabilities.CurrentTransform,
                            CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr,
                            PresentMode = selectedMode,
                            Clipped = true,
                        };
                        Result swapchainResult = swapchainApi.CreateSwapchain(
                            logicalDevice,
                            in swapchainCreateInfo,
                            null,
                            out SwapchainKHR swapchain
                        );
                        if (swapchainResult != Result.Success)
                            throw new RenderDeviceException(
                                $"Vulkan swapchain creation failed: {swapchainResult}."
                            );
                        try
                        {
                            uint swapchainImageCount = 0;
                            Result imageResult = swapchainApi.GetSwapchainImages(
                                logicalDevice,
                                swapchain,
                                ref swapchainImageCount,
                                null
                            );
                            if (imageResult != Result.Success)
                                throw new RenderDeviceException(
                                    $"Vulkan swapchain image enumeration failed: {imageResult}."
                                );
                            VkImage[] swapchainImages = new VkImage[swapchainImageCount];
                            Result imageArrayResult;
                            uint imageReadCount = swapchainImageCount;
                            fixed (VkImage* imagePointer = swapchainImages)
                                imageArrayResult = swapchainApi.GetSwapchainImages(
                                    logicalDevice,
                                    swapchain,
                                    &imageReadCount,
                                    imagePointer
                                );
                            if (imageArrayResult != Result.Success || swapchainImageCount == 0)
                                throw new RenderDeviceException(
                                    $"Vulkan swapchain image read failed: {imageArrayResult}."
                                );
                            ImageViewCreateInfo viewCreateInfo = new()
                            {
                                SType = StructureType.ImageViewCreateInfo,
                                Image = swapchainImages[0],
                                ViewType = ImageViewType.Type2D,
                                Format = selectedFormat.Format,
                                Components = new ComponentMapping
                                {
                                    R = ComponentSwizzle.Identity,
                                    G = ComponentSwizzle.Identity,
                                    B = ComponentSwizzle.Identity,
                                    A = ComponentSwizzle.Identity,
                                },
                                SubresourceRange = new ImageSubresourceRange
                                {
                                    AspectMask = ImageAspectFlags.ColorBit,
                                    BaseMipLevel = 0,
                                    LevelCount = 1,
                                    BaseArrayLayer = 0,
                                    LayerCount = 1,
                                },
                            };
                            Result viewResult = vk.CreateImageView(
                                logicalDevice,
                                in viewCreateInfo,
                                null,
                                out ImageView imageView
                            );
                            if (viewResult != Result.Success)
                                throw new RenderDeviceException(
                                    $"Vulkan swapchain image view creation failed: {viewResult}."
                                );
                            bool imageViewCreated = true;
                            bool renderPassFramebufferCreated = false;
                            try
                            {
                                AttachmentDescription attachment = new()
                                {
                                    Format = selectedFormat.Format,
                                    Samples = SampleCountFlags.Count1Bit,
                                    LoadOp = AttachmentLoadOp.Clear,
                                    StoreOp = AttachmentStoreOp.Store,
                                    StencilLoadOp = AttachmentLoadOp.DontCare,
                                    StencilStoreOp = AttachmentStoreOp.DontCare,
                                    InitialLayout = ImageLayout.Undefined,
                                    FinalLayout = ImageLayout.PresentSrcKhr,
                                };
                                AttachmentReference attachmentReference = new()
                                {
                                    Attachment = 0,
                                    Layout = ImageLayout.ColorAttachmentOptimal,
                                };
                                SubpassDescription subpass = new()
                                {
                                    PipelineBindPoint = PipelineBindPoint.Graphics,
                                    ColorAttachmentCount = 1,
                                    PColorAttachments = &attachmentReference,
                                };
                                RenderPassCreateInfo renderPassCreateInfo = new()
                                {
                                    SType = StructureType.RenderPassCreateInfo,
                                    AttachmentCount = 1,
                                    PAttachments = &attachment,
                                    SubpassCount = 1,
                                    PSubpasses = &subpass,
                                };
                                Result renderPassResult = vk.CreateRenderPass(
                                    logicalDevice,
                                    in renderPassCreateInfo,
                                    null,
                                    out RenderPass renderPass
                                );
                                if (renderPassResult != Result.Success)
                                    throw new RenderDeviceException(
                                        $"Vulkan render pass creation failed: {renderPassResult}."
                                    );
                                try
                                {
                                    FramebufferCreateInfo framebufferCreateInfo = new()
                                    {
                                        SType = StructureType.FramebufferCreateInfo,
                                        RenderPass = renderPass,
                                        AttachmentCount = 1,
                                        PAttachments = &imageView,
                                        Width = extent.Width,
                                        Height = extent.Height,
                                        Layers = 1,
                                    };
                                    Result framebufferResult = vk.CreateFramebuffer(
                                        logicalDevice,
                                        in framebufferCreateInfo,
                                        null,
                                        out Framebuffer framebuffer
                                    );
                                    if (framebufferResult != Result.Success)
                                        throw new RenderDeviceException(
                                            $"Vulkan framebuffer creation failed: {framebufferResult}."
                                        );
                                    renderPassFramebufferCreated = true;
                                    vk.DestroyFramebuffer(logicalDevice, framebuffer, null);
                                }
                                finally
                                {
                                    vk.DestroyRenderPass(logicalDevice, renderPass, null);
                                }
                            }
                            finally
                            {
                                vk.DestroyImageView(logicalDevice, imageView, null);
                            }
                            CommandPoolCreateInfo poolCreateInfo = new()
                            {
                                SType = StructureType.CommandPoolCreateInfo,
                                QueueFamilyIndex = selectedQueueFamily,
                                Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
                            };
                            Result poolResult = vk.CreateCommandPool(
                                logicalDevice,
                                in poolCreateInfo,
                                null,
                                out CommandPool commandPool
                            );
                            if (poolResult != Result.Success)
                                throw new RenderDeviceException(
                                    $"Vulkan command pool creation failed: {poolResult}."
                                );
                            bool commandBufferCreated = false;
                            try
                            {
                                CommandBufferAllocateInfo allocateInfo = new()
                                {
                                    SType = StructureType.CommandBufferAllocateInfo,
                                    CommandPool = commandPool,
                                    Level = CommandBufferLevel.Primary,
                                    CommandBufferCount = 1,
                                };
                                Result allocResult = vk.AllocateCommandBuffers(
                                    logicalDevice,
                                    in allocateInfo,
                                    out CommandBuffer commandBuffer
                                );
                                if (allocResult != Result.Success)
                                    throw new RenderDeviceException(
                                        $"Vulkan command buffer allocation failed: {allocResult}."
                                    );
                                commandBufferCreated = true;
                                vk.FreeCommandBuffers(
                                    logicalDevice,
                                    commandPool,
                                    1,
                                    &commandBuffer
                                );
                            }
                            finally
                            {
                                vk.DestroyCommandPool(logicalDevice, commandPool, null);
                            }
                            SemaphoreCreateInfo semaphoreCreateInfo = new()
                            {
                                SType = StructureType.SemaphoreCreateInfo,
                            };
                            Result semaphoreResult = vk.CreateSemaphore(
                                logicalDevice,
                                in semaphoreCreateInfo,
                                null,
                                out VkSemaphore imageAvailable
                            );
                            if (semaphoreResult != Result.Success)
                                throw new RenderDeviceException(
                                    $"Vulkan semaphore creation failed: {semaphoreResult}."
                                );
                            bool imageAcquired = false;
                            uint acquiredImageIndex = 0;
                            bool framePresented = false;
                            bool clearRecorded = false;
                            try
                            {
                                Result acquireResult = swapchainApi.AcquireNextImage(
                                    logicalDevice,
                                    swapchain,
                                    ulong.MaxValue,
                                    imageAvailable,
                                    default,
                                    &acquiredImageIndex
                                );
                                if (
                                    acquireResult != Result.Success
                                    && acquireResult != Result.SuboptimalKhr
                                )
                                    throw new RenderDeviceException(
                                        $"Vulkan acquire-next-image failed: {acquireResult}."
                                    );
                                imageAcquired = true;
                                Result renderSemaphoreResult = vk.CreateSemaphore(
                                    logicalDevice,
                                    in semaphoreCreateInfo,
                                    null,
                                    out VkSemaphore renderFinished
                                );
                                if (renderSemaphoreResult != Result.Success)
                                    throw new RenderDeviceException(
                                        $"Vulkan present semaphore creation failed: {renderSemaphoreResult}."
                                    );
                                try
                                {
                                    bool canTransferClear =
                                        selectedCapabilities.SupportedUsageFlags.HasFlag(
                                            ImageUsageFlags.TransferDstBit
                                        );
                                    CommandPool clearPool = default;
                                    CommandBuffer clearBuffer = default;
                                    bool clearPoolCreated = false;
                                    bool clearBufferAllocated = false;
                                    try
                                    {
                                        CommandPoolCreateInfo clearPoolCreateInfo = new()
                                        {
                                            SType = StructureType.CommandPoolCreateInfo,
                                            QueueFamilyIndex = selectedQueueFamily,
                                        };
                                        Result clearPoolResult = vk.CreateCommandPool(
                                            logicalDevice,
                                            in clearPoolCreateInfo,
                                            null,
                                            out clearPool
                                        );
                                        if (clearPoolResult != Result.Success)
                                            throw new RenderDeviceException(
                                                $"Vulkan clear command pool creation failed: {clearPoolResult}."
                                            );
                                        clearPoolCreated = true;
                                        if (canTransferClear)
                                        {
                                            CommandBufferAllocateInfo clearAllocateInfo = new()
                                            {
                                                SType = StructureType.CommandBufferAllocateInfo,
                                                CommandPool = clearPool,
                                                Level = CommandBufferLevel.Primary,
                                                CommandBufferCount = 1,
                                            };
                                            Result clearAllocateResult = vk.AllocateCommandBuffers(
                                                logicalDevice,
                                                in clearAllocateInfo,
                                                out clearBuffer
                                            );
                                            if (clearAllocateResult != Result.Success)
                                                throw new RenderDeviceException(
                                                    $"Vulkan clear command buffer allocation failed: {clearAllocateResult}."
                                                );
                                            clearBufferAllocated = true;
                                            CommandBufferBeginInfo clearBeginInfo = new()
                                            {
                                                SType = StructureType.CommandBufferBeginInfo,
                                            };
                                            Result beginResult = vk.BeginCommandBuffer(
                                                clearBuffer,
                                                in clearBeginInfo
                                            );
                                            if (beginResult != Result.Success)
                                                throw new RenderDeviceException(
                                                    $"Vulkan clear command buffer begin failed: {beginResult}."
                                                );
                                            VkImage clearImage = swapchainImages[
                                                acquiredImageIndex
                                            ];
                                            ImageSubresourceRange clearRange = new()
                                            {
                                                AspectMask = ImageAspectFlags.ColorBit,
                                                BaseMipLevel = 0,
                                                LevelCount = 1,
                                                BaseArrayLayer = 0,
                                                LayerCount = 1,
                                            };
                                            ImageMemoryBarrier toTransfer = new()
                                            {
                                                SType = StructureType.ImageMemoryBarrier,
                                                OldLayout = ImageLayout.Undefined,
                                                NewLayout = ImageLayout.TransferDstOptimal,
                                                SrcQueueFamilyIndex = uint.MaxValue,
                                                DstQueueFamilyIndex = uint.MaxValue,
                                                Image = clearImage,
                                                SubresourceRange = clearRange,
                                                SrcAccessMask = 0,
                                                DstAccessMask = AccessFlags.TransferWriteBit,
                                            };
                                            vk.CmdPipelineBarrier(
                                                clearBuffer,
                                                PipelineStageFlags.TopOfPipeBit,
                                                PipelineStageFlags.TransferBit,
                                                0,
                                                0,
                                                null,
                                                0,
                                                null,
                                                1,
                                                &toTransfer
                                            );
                                            ClearColorValue clearColor = new()
                                            {
                                                Float32_0 = 0.25f,
                                                Float32_1 = 0.5f,
                                                Float32_2 = 0.75f,
                                                Float32_3 = 1f,
                                            };
                                            vk.CmdClearColorImage(
                                                clearBuffer,
                                                clearImage,
                                                ImageLayout.TransferDstOptimal,
                                                &clearColor,
                                                1,
                                                &clearRange
                                            );
                                            ImageMemoryBarrier toPresent = new()
                                            {
                                                SType = StructureType.ImageMemoryBarrier,
                                                OldLayout = ImageLayout.TransferDstOptimal,
                                                NewLayout = ImageLayout.PresentSrcKhr,
                                                SrcQueueFamilyIndex = uint.MaxValue,
                                                DstQueueFamilyIndex = uint.MaxValue,
                                                Image = clearImage,
                                                SubresourceRange = clearRange,
                                                SrcAccessMask = AccessFlags.TransferWriteBit,
                                                DstAccessMask = 0,
                                            };
                                            vk.CmdPipelineBarrier(
                                                clearBuffer,
                                                PipelineStageFlags.TransferBit,
                                                PipelineStageFlags.BottomOfPipeBit,
                                                0,
                                                0,
                                                null,
                                                0,
                                                null,
                                                1,
                                                &toPresent
                                            );
                                            Result endResult = vk.EndCommandBuffer(clearBuffer);
                                            if (endResult != Result.Success)
                                                throw new RenderDeviceException(
                                                    $"Vulkan clear command buffer end failed: {endResult}."
                                                );
                                            clearRecorded = true;
                                        }
                                        SubmitInfo submitInfo = new()
                                        {
                                            SType = StructureType.SubmitInfo,
                                            WaitSemaphoreCount = 1,
                                            PWaitSemaphores = &imageAvailable,
                                            SignalSemaphoreCount = 1,
                                            PSignalSemaphores = &renderFinished,
                                            CommandBufferCount = clearBufferAllocated ? 1u : 0u,
                                            PCommandBuffers = clearBufferAllocated
                                                ? &clearBuffer
                                                : null,
                                        };
                                        Result submitResult = vk.QueueSubmit(
                                            queue,
                                            1,
                                            &submitInfo,
                                            default
                                        );
                                        if (submitResult != Result.Success)
                                            throw new RenderDeviceException(
                                                $"Vulkan queue submit failed: {submitResult}."
                                            );
                                        PresentInfoKHR presentInfo = new()
                                        {
                                            SType = StructureType.PresentInfoKhr,
                                            WaitSemaphoreCount = 1,
                                            PWaitSemaphores = &renderFinished,
                                            SwapchainCount = 1,
                                            PSwapchains = &swapchain,
                                            PImageIndices = &acquiredImageIndex,
                                        };
                                        Result presentResult = swapchainApi.QueuePresent(
                                            queue,
                                            in presentInfo
                                        );
                                        if (
                                            presentResult != Result.Success
                                            && presentResult != Result.SuboptimalKhr
                                        )
                                            throw new RenderDeviceException(
                                                $"Vulkan queue present failed: {presentResult}."
                                            );
                                        vk.QueueWaitIdle(queue);
                                        framePresented = presentResult == Result.Success;
                                    }
                                    finally
                                    {
                                        if (clearBufferAllocated)
                                            vk.FreeCommandBuffers(
                                                logicalDevice,
                                                clearPool,
                                                1,
                                                &clearBuffer
                                            );
                                        if (clearPoolCreated)
                                            vk.DestroyCommandPool(logicalDevice, clearPool, null);
                                    }
                                }
                                finally
                                {
                                    vk.DestroySemaphore(logicalDevice, renderFinished, null);
                                }
                            }
                            finally
                            {
                                vk.DestroySemaphore(logicalDevice, imageAvailable, null);
                            }
                            output[0] = output[0] with
                            {
                                LogicalDeviceCreated = true,
                                SwapchainImageCount = (int)swapchainImageCount,
                                ImageViewCreated = imageViewCreated,
                                RenderPassFramebufferCreated = renderPassFramebufferCreated,
                                UsedImageCount = imageCount,
                                TransferClearSupported = transferClearSupported,
                                CommandBufferCreated = commandBufferCreated,
                                ImageAcquired = imageAcquired,
                                AcquiredImageIndex = acquiredImageIndex,
                                FramePresented = framePresented,
                                ClearRecorded = clearRecorded,
                            };
                        }
                        finally
                        {
                            swapchainApi.DestroySwapchain(logicalDevice, swapchain, null);
                        }
                    }
                    finally
                    {
                        vk.DestroyDevice(logicalDevice, null);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(swapchainExtensionName);
                }
            }
            return output;
        }
        finally
        {
            if (surface.Handle != 0)
                surfaceApi?.DestroySurface(instance, surface, null);
            if (instanceCreated)
                vk!.DestroyInstance(instance, null);
            vk?.Dispose();
            foreach (IntPtr name in extensionNames)
                Marshal.FreeHGlobal(name);
            window.Dispose();
        }
    }
}

