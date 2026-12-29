using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Core;
using Silk.NET.Core.Native;
using Silk.NET.GLFW;
using Silk.NET.Maths;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using Silk.NET.Windowing;
using SilkEngine.Asset;
using SilkEngine.Rendering.Assets;
using SilkEngine.Rendering.BuiltIn;

namespace SilkEngine.Rendering.Vulkan;

/// <summary>Minimal real Vulkan backend that presents a cleared window image through the command queue.</summary>
public sealed unsafe class SilkVulkanBackend : RenderBackendBase
{
    private bool _captureWindowReadbackRequested;

    /// <summary>Creates the Vulkan backend with an optional project-supplied render resource table.</summary>
    public SilkVulkanBackend()
        : base(BuiltInRenderAssets.CreateBindingTable()) { }

    internal bool CaptureWindowReadback
    {
        set
        {
            _captureWindowReadbackRequested = value;
            if (Device is VulkanClearDevice device)
                device.CaptureWindowReadback = value;
        }
    }

    public override string Name => "Silk.NET Vulkan Clear Backend";

    /// <inheritdoc />
    public override void PrepareAssets() => Assets.Drain(RequireDevice());

    /// <inheritdoc />
    protected override void OnDisposeCore()
    {
        if (Device is { } device)
        {
            Assets.Dispose(device);
        }
        base.OnDisposeCore();
    }

    protected override IRenderDevice CreateDevice()
    {
        var device = new VulkanClearDevice();
        device.CaptureWindowReadback = _captureWindowReadbackRequested;
        device.Initialize();
        return device;
    }
}

/// <summary>Vulkan device/surface subset used by clear-only project pipelines.</summary>
internal sealed unsafe class VulkanClearDevice : IRenderDevice, IRenderSurface
{
    private IWindow _window = null!;
    private Vk _vk = null!;
    private Instance _instance;
    private KhrSurface _surfaceApi = null!;
    private KhrSwapchain _swapchainApi = null!;
    private SurfaceKHR _surface;
    private PhysicalDevice _physicalDevice;
    private Device _device;
    private Queue _queue;
    private SwapchainKHR _swapchain;
    private Silk.NET.Vulkan.Image[] _images = [];
    private bool _captureWindowReadback;
    private bool _swapchainSupportsTransferSrc;
    private byte[]? _lastWindowPixels;

    internal bool CaptureWindowReadback
    {
        get => _captureWindowReadback;
        set => _captureWindowReadback = value;
    }

    internal byte[]? LastWindowPixels => _lastWindowPixels;
    private ImageView[] _imageViews = [];
    private RenderPass _windowRenderPass;
    private Framebuffer[] _windowFramebuffers = [];
    private Silk.NET.Vulkan.Image _windowDepthImage;
    private DeviceMemory _windowDepthMemory;
    private ImageView _windowDepthView;
    private float _pendingClearDepth = 1f;
    private Format _format;
    private Extent2D _extent;
    private uint _queueFamily;
    private CommandPool _commandPool;
    private CommandBuffer _commandBuffer;
    private Color _pendingClear = new(0.1f, 0.12f, 0.16f, 1f);
    private bool _clearRequested;
    private bool _disposed;
    private int _viewportWidth;
    private int _viewportHeight;
    private int _viewportX;
    private int _viewportY;
    private int _scissorX;
    private int _scissorY;
    private int _scissorWidth;
    private int _scissorHeight;
    private bool _hasScissor;

    private readonly record struct ShaderRecord(
        ShaderModule Module,
        string VertexEntry,
        string FragmentEntry
    );

    private readonly Dictionary<uint, ShaderRecord> _shaders = new();

    private readonly record struct UniformBinding(uint Binding, uint Size);

    private readonly record struct PipelineRecord(
        Pipeline Pipeline,
        PipelineLayout Layout,
        DescriptorSetLayout DescriptorSetLayout,
        UniformBinding[] Uniforms
    );

    private readonly Dictionary<uint, PipelineRecord> _pipelines = new();

    private readonly record struct BufferRecord(
        Silk.NET.Vulkan.Buffer Buffer,
        DeviceMemory Memory,
        ulong Size
    );

    private readonly Dictionary<uint, BufferRecord> _buffers = new();

    private readonly record struct TextureRecord(
        Silk.NET.Vulkan.Image Image,
        DeviceMemory Memory,
        ImageView View,
        Sampler Sampler,
        int Width,
        int Height,
        bool Owned
    );

    private readonly Dictionary<uint, TextureRecord> _textures = new();

    private readonly record struct RenderTargetRecord(
        Silk.NET.Vulkan.Image ColorImage,
        DeviceMemory ColorMemory,
        ImageView ColorView,
        Sampler Sampler,
        Silk.NET.Vulkan.Image DepthImage,
        DeviceMemory DepthMemory,
        ImageView DepthView,
        bool HasDepth,
        RenderPass RenderPass,
        Framebuffer Framebuffer,
        uint Width,
        uint Height,
        TextureFormat Format
    );

    private readonly Dictionary<uint, RenderTargetRecord> _renderTargets = new();
    private readonly Dictionary<
        uint,
        (Silk.NET.Vulkan.Buffer Buffer, ulong Offset, ulong Range)
    > _boundUniforms = new();
    private TextureRecord? _boundTexture;
    private DescriptorPool _descriptorPool;

    private abstract record FrameOp;

    private sealed record BindTargetOp(RenderTargetHandle Target) : FrameOp;

    private sealed record ClearColorOp(Color Color) : FrameOp;

    private sealed record ClearDepthOp(float Depth) : FrameOp;

    private sealed record DrawOp(
        PipelineRecord? Pipeline,
        Silk.NET.Vulkan.Buffer VertexBuffer,
        bool HasVertexBuffer,
        Silk.NET.Vulkan.Buffer IndexBuffer,
        bool HasIndexBuffer,
        IndexType IndexType,
        bool Indexed,
        int Count,
        int Start,
        int BaseVertex,
        int StartVertex,
        Dictionary<uint, (Silk.NET.Vulkan.Buffer Buffer, ulong Offset, ulong Range)> Uniforms,
        TextureRecord? Texture,
        int ViewportX,
        int ViewportY,
        int ViewportWidth,
        int ViewportHeight,
        int ScissorX,
        int ScissorY,
        int ScissorWidth,
        int ScissorHeight,
        bool HasScissor
    ) : FrameOp;

    private readonly List<FrameOp> _frameOps = new();
    private bool _usesOffscreenTarget;
    private uint _nextResourceId = 1000;
    private PipelineRecord? _boundPipeline;
    private Silk.NET.Vulkan.Buffer _boundVertexBuffer;
    private bool _hasBoundVertexBuffer;
    private int _pendingVertexCount;
    private int _pendingStartVertex;
    private Silk.NET.Vulkan.Buffer _boundIndexBuffer;
    private bool _hasBoundIndexBuffer;
    private IndexType _boundIndexType;
    private int _pendingIndexCount;
    private int _pendingIndexStart;
    private int _pendingBaseVertex;

    public bool IsClosing => _window.IsClosing;

    public bool RequiresSpirVShaders => true;

    public (int Width, int Height) FramebufferSize
    {
        get
        {
            Vector2D<int> size = _window.FramebufferSize;
            return (size.X, size.Y);
        }
    }

    internal (uint Width, uint Height) SwapchainExtent => (_extent.Width, _extent.Height);

    internal void ResizeWindow(int width, int height)
    {
        if (_window.Handle != 0)
            Glfw.GetApi().SetWindowSize((WindowHandle*)_window.Handle, width, height);
    }

    internal void Initialize()
    {
        var options = WindowOptions.Default;
        options.API = GraphicsAPI.None;
        options.Size = new Vector2D<int>(
            Application.WindowInitialSize.X,
            Application.WindowInitialSize.Y
        );
        _window = Window.Create(options);
        _window.Initialize();

        IntPtr[] extensionNames =
        [
            Marshal.StringToHGlobalAnsi("VK_KHR_surface"),
            Marshal.StringToHGlobalAnsi("VK_KHR_win32_surface"),
        ];
        try
        {
            _vk = Vk.GetApi();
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
            InstanceCreateInfo instanceCreateInfo = new()
            {
                SType = StructureType.InstanceCreateInfo,
                PApplicationInfo = &application,
                EnabledExtensionCount = (uint)extensionNames.Length,
                PpEnabledExtensionNames = (byte**)names,
            };
            Check(_vk.CreateInstance(in instanceCreateInfo, null, out _instance), "instance");
            Check(
                _vk.TryGetInstanceExtension(_instance, out KhrSurface surfaceApi)
                    ? Result.Success
                    : Result.ErrorExtensionNotPresent,
                "VK_KHR_surface"
            );
            _surfaceApi = surfaceApi;

            VkNonDispatchableHandle surfaceHandle;
            int surfaceResult = Glfw.GetApi()
                .CreateWindowSurface(
                    new VkHandle(_instance.Handle),
                    (WindowHandle*)_window.Handle,
                    null,
                    &surfaceHandle
                );
            if (surfaceResult != 0)
                throw new RenderDeviceException($"GLFW Vulkan surface failed: {surfaceResult}.");
            _surface = new SurfaceKHR((ulong?)surfaceHandle.Handle);

            uint deviceCount = 0;
            Check(
                _vk.EnumeratePhysicalDevices(_instance, ref deviceCount, null),
                "enumerate devices"
            );
            PhysicalDevice[] devices = new PhysicalDevice[deviceCount];
            fixed (PhysicalDevice* devicePointer = devices)
                Check(
                    _vk.EnumeratePhysicalDevices(_instance, ref deviceCount, devicePointer),
                    "read devices"
                );

            SurfaceFormatKHR chosenFormat = default;
            bool found = false;
            foreach (PhysicalDevice candidate in devices)
            {
                uint familyCount = 0;
                _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familyCount, null);
                QueueFamilyProperties[] families = new QueueFamilyProperties[familyCount];
                fixed (QueueFamilyProperties* familyPointer = families)
                    _vk.GetPhysicalDeviceQueueFamilyProperties(
                        candidate,
                        ref familyCount,
                        familyPointer
                    );
                uint presentFamily = uint.MaxValue;
                for (uint family = 0; family < familyCount; family++)
                {
                    if (!families[family].QueueFlags.HasFlag(QueueFlags.GraphicsBit))
                        continue;
                    _surfaceApi.GetPhysicalDeviceSurfaceSupport(
                        candidate,
                        family,
                        _surface,
                        out Bool32 supported
                    );
                    if (supported)
                    {
                        presentFamily = family;
                        break;
                    }
                }
                if (presentFamily == uint.MaxValue)
                    continue;
                uint formatCount = 0;
                _surfaceApi.GetPhysicalDeviceSurfaceFormats(
                    candidate,
                    _surface,
                    ref formatCount,
                    null
                );
                SurfaceFormatKHR[] formats = new SurfaceFormatKHR[formatCount];
                fixed (SurfaceFormatKHR* formatPointer = formats)
                    _surfaceApi.GetPhysicalDeviceSurfaceFormats(
                        candidate,
                        _surface,
                        ref formatCount,
                        formatPointer
                    );
                SurfaceFormatKHR first = formats[0];
                foreach (SurfaceFormatKHR item in formats)
                {
                    if (
                        item.ColorSpace == ColorSpaceKHR.SpaceSrgbNonlinearKhr
                        && item.Format is Format.B8G8R8A8Unorm or Format.R8G8B8A8Unorm
                    )
                    {
                        first = item;
                        break;
                    }
                }
                _physicalDevice = candidate;
                _queueFamily = presentFamily;
                chosenFormat = first;
                found = true;
                break;
            }
            if (!found)
                throw new RenderDeviceException(
                    "No Vulkan device with graphics+present family supports the window surface."
                );

            float priority = 1f;
            DeviceQueueCreateInfo queueCreateInfo = new()
            {
                SType = StructureType.DeviceQueueCreateInfo,
                QueueFamilyIndex = _queueFamily,
                QueueCount = 1,
                PQueuePriorities = &priority,
            };
            IntPtr swapchainExtension = Marshal.StringToHGlobalAnsi("VK_KHR_swapchain");
            try
            {
                IntPtr* deviceExtensions = stackalloc IntPtr[1];
                deviceExtensions[0] = swapchainExtension;
                DeviceCreateInfo deviceCreateInfo = new()
                {
                    SType = StructureType.DeviceCreateInfo,
                    QueueCreateInfoCount = 1,
                    PQueueCreateInfos = &queueCreateInfo,
                    EnabledExtensionCount = 1,
                    PpEnabledExtensionNames = (byte**)deviceExtensions,
                };
                Check(
                    _vk.CreateDevice(_physicalDevice, in deviceCreateInfo, null, out _device),
                    "logical device"
                );
            }
            finally
            {
                Marshal.FreeHGlobal(swapchainExtension);
            }
            _vk.GetDeviceQueue(_device, _queueFamily, 0, out _queue);
            if (!_vk.TryGetDeviceExtension(_instance, _device, out KhrSwapchain swapchainApi))
                throw new RenderDeviceException("VK_KHR_swapchain entry points are unavailable.");
            _swapchainApi = swapchainApi;

            SurfaceCapabilitiesKHR capabilities;
            Check(
                _surfaceApi.GetPhysicalDeviceSurfaceCapabilities(
                    _physicalDevice,
                    _surface,
                    out capabilities
                ),
                "surface capabilities"
            );
            (uint W, uint H)? extent = SurfaceExtentPolicy.Select(
                ((uint)_window.FramebufferSize.X, (uint)_window.FramebufferSize.Y),
                (capabilities.CurrentExtent.Width, capabilities.CurrentExtent.Height),
                (capabilities.MinImageExtent.Width, capabilities.MinImageExtent.Height),
                (capabilities.MaxImageExtent.Width, capabilities.MaxImageExtent.Height)
            );
            if (extent is null)
                throw new RenderDeviceException(
                    "Vulkan surface has no drawable extent at startup."
                );
            _extent = new Extent2D(extent.Value.W, extent.Value.H);
            _format = chosenFormat.Format;
            uint imageCount = capabilities.MinImageCount + 1;
            if (capabilities.MaxImageCount > 0 && imageCount > capabilities.MaxImageCount)
                imageCount = capabilities.MaxImageCount;
            uint modeCount = 0;
            _surfaceApi.GetPhysicalDeviceSurfacePresentModes(
                _physicalDevice,
                _surface,
                ref modeCount,
                null
            );
            PresentModeKHR[] modes = new PresentModeKHR[modeCount];
            fixed (PresentModeKHR* modePointer = modes)
                _surfaceApi.GetPhysicalDeviceSurfacePresentModes(
                    _physicalDevice,
                    _surface,
                    ref modeCount,
                    modePointer
                );
            PresentModeKHR presentMode = modes.Contains(PresentModeKHR.FifoKhr)
                ? PresentModeKHR.FifoKhr
                : modes[0];
            ImageUsageFlags usage = ImageUsageFlags.ColorAttachmentBit;
            if (capabilities.SupportedUsageFlags.HasFlag(ImageUsageFlags.TransferDstBit))
                usage |= ImageUsageFlags.TransferDstBit;
            if (capabilities.SupportedUsageFlags.HasFlag(ImageUsageFlags.TransferSrcBit))
                usage |= ImageUsageFlags.TransferSrcBit;
            _swapchainSupportsTransferSrc = usage.HasFlag(ImageUsageFlags.TransferSrcBit);

            SwapchainCreateInfoKHR swapchainCreateInfo = new()
            {
                SType = StructureType.SwapchainCreateInfoKhr,
                Surface = _surface,
                MinImageCount = imageCount,
                ImageFormat = chosenFormat.Format,
                ImageColorSpace = chosenFormat.ColorSpace,
                ImageExtent = _extent,
                ImageArrayLayers = 1,
                ImageUsage = usage,
                ImageSharingMode = SharingMode.Exclusive,
                PreTransform = capabilities.CurrentTransform,
                CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr,
                PresentMode = presentMode,
                Clipped = true,
            };
            Check(
                _swapchainApi.CreateSwapchain(
                    _device,
                    in swapchainCreateInfo,
                    null,
                    out _swapchain
                ),
                "swapchain"
            );
            uint actualImages = 0;
            _swapchainApi.GetSwapchainImages(_device, _swapchain, ref actualImages, null);
            _images = new Silk.NET.Vulkan.Image[actualImages];
            fixed (Silk.NET.Vulkan.Image* imagePointer = _images)
                Check(
                    _swapchainApi.GetSwapchainImages(
                        _device,
                        _swapchain,
                        ref actualImages,
                        imagePointer
                    ),
                    "swapchain images"
                );
            CreateWindowAttachments();

            CommandPoolCreateInfo poolInfo = new()
            {
                SType = StructureType.CommandPoolCreateInfo,
                QueueFamilyIndex = _queueFamily,
                Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
            };
            Check(
                _vk.CreateCommandPool(_device, in poolInfo, null, out _commandPool),
                "command pool"
            );
            CommandBufferAllocateInfo allocateInfo = new()
            {
                SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = _commandPool,
                Level = CommandBufferLevel.Primary,
                CommandBufferCount = 1,
            };
            Check(
                _vk.AllocateCommandBuffers(_device, in allocateInfo, out _commandBuffer),
                "command buffer"
            );
            DescriptorPoolSize[] poolSizes =
            [
                new() { Type = DescriptorType.UniformBuffer, DescriptorCount = 128 },
                new() { Type = DescriptorType.CombinedImageSampler, DescriptorCount = 128 },
            ];
            fixed (DescriptorPoolSize* poolSizePtr = poolSizes)
            {
                DescriptorPoolCreateInfo descriptorPoolInfo = new()
                {
                    SType = StructureType.DescriptorPoolCreateInfo,
                    Flags = DescriptorPoolCreateFlags.FreeDescriptorSetBit,
                    MaxSets = 128,
                    PoolSizeCount = (uint)poolSizes.Length,
                    PPoolSizes = poolSizePtr,
                };
                Check(
                    _vk.CreateDescriptorPool(
                        _device,
                        &descriptorPoolInfo,
                        null,
                        out _descriptorPool
                    ),
                    "descriptor pool"
                );
            }
        }
        finally
        {
            foreach (IntPtr name in extensionNames)
                Marshal.FreeHGlobal(name);
        }
    }

    public void PumpEvents() => _window.DoEvents();

    public void BindRenderTarget(RenderTargetHandle target)
    {
        if (target.Id != 0 && !_renderTargets.ContainsKey(target.Id))
            throw new ArgumentException(
                $"Unknown render target handle {target.Id}.",
                nameof(target)
            );
        if (target.Id != 0)
            _usesOffscreenTarget = true;
        _frameOps.Add(new BindTargetOp(target));
    }

    public void UnbindRenderTarget() { }

    public void SetViewport(int x, int y, int width, int height)
    {
        _viewportX = x;
        _viewportY = y;
        _viewportWidth = width;
        _viewportHeight = height;
    }

    public void ClearColor(Color color)
    {
        _frameOps.Add(new ClearColorOp(color));
        _pendingClear = color;
        _clearRequested = true;
    }

    public unsafe void Present()
    {
        if (_disposed || _window.IsClosing || !_clearRequested)
            return;
        _vk.QueueWaitIdle(_queue);
        Check(_vk.ResetDescriptorPool(_device, _descriptorPool, 0), "reset descriptor pool");
        int windowWidth = _window.FramebufferSize.X;
        int windowHeight = _window.FramebufferSize.Y;
        if (windowWidth <= 0 || windowHeight <= 0)
            return;
        if ((uint)windowWidth != _extent.Width || (uint)windowHeight != _extent.Height)
            RecreateSwapchain((uint)windowWidth, (uint)windowHeight);
        uint index = 0;
        var semaphoreInfo = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        Check(
            _vk.CreateSemaphore(
                _device,
                in semaphoreInfo,
                null,
                out Silk.NET.Vulkan.Semaphore available
            ),
            "available semaphore"
        );
        try
        {
            (Result acquireResult, index) = AcquireImage(available);
            if (acquireResult == Result.ErrorOutOfDateKhr)
            {
                _vk.QueueWaitIdle(_queue);
                Silk.NET.Vulkan.Semaphore replacement = CreateSemaphore("available semaphore");
                _vk.DestroySemaphore(_device, available, null);
                available = replacement;
                RecreateSwapchain((uint)windowWidth, (uint)windowHeight);
                (acquireResult, index) = AcquireImage(available);
            }
            Check(acquireResult, "acquire");
            Check(_vk.ResetCommandBuffer(_commandBuffer, 0), "reset command buffer");
            CommandBufferBeginInfo beginInfo = new()
            {
                SType = StructureType.CommandBufferBeginInfo,
            };
            Check(_vk.BeginCommandBuffer(_commandBuffer, in beginInfo), "begin command buffer");
            if (_usesOffscreenTarget)
            {
                ReplayMultiPass(index);
            }
            else
            {
                var clear = new ClearValue
                {
                    Color = new ClearColorValue
                    {
                        Float32_0 = _pendingClear.R,
                        Float32_1 = _pendingClear.G,
                        Float32_2 = _pendingClear.B,
                        Float32_3 = _pendingClear.A,
                    },
                };
                var depthClear = new ClearValue
                {
                    DepthStencil = new ClearDepthStencilValue { Depth = _pendingClearDepth },
                };
                ClearValue[] clearValues = [clear, depthClear];
                fixed (ClearValue* clearValuePtr = clearValues)
                {
                    RenderPassBeginInfo renderPassBegin = new()
                    {
                        SType = StructureType.RenderPassBeginInfo,
                        RenderPass = _windowRenderPass,
                        Framebuffer = _windowFramebuffers[index],
                        RenderArea = new Rect2D { Offset = new Offset2D(0, 0), Extent = _extent },
                        ClearValueCount = (uint)clearValues.Length,
                        PClearValues = clearValuePtr,
                    };
                    _vk.CmdBeginRenderPass(
                        _commandBuffer,
                        &renderPassBegin,
                        SubpassContents.Inline
                    );
                }
                if (
                    _boundPipeline is { } boundPipeline
                    && (_pendingVertexCount > 0 || _pendingIndexCount > 0)
                )
                {
                    _vk.CmdBindPipeline(
                        _commandBuffer,
                        PipelineBindPoint.Graphics,
                        boundPipeline.Pipeline
                    );
                    var viewport = new Viewport
                    {
                        X = _viewportX,
                        Y = _extent.Height - _viewportY,
                        Width = _viewportWidth > 0 ? _viewportWidth : (float)_extent.Width,
                        Height = -(_viewportHeight > 0 ? _viewportHeight : (float)_extent.Height),
                        MinDepth = 0,
                        MaxDepth = 1,
                    };
                    var scissor = _hasScissor
                        ? new Rect2D
                        {
                            Offset = new Offset2D(
                                _scissorX,
                                (int)_extent.Height - (_scissorY + _scissorHeight)
                            ),
                            Extent = new Extent2D((uint)_scissorWidth, (uint)_scissorHeight),
                        }
                        : new Rect2D { Offset = new Offset2D(0, 0), Extent = _extent };
                    _vk.CmdSetViewport(_commandBuffer, 0, 1, &viewport);
                    _vk.CmdSetScissor(_commandBuffer, 0, 1, &scissor);
                    if (boundPipeline.DescriptorSetLayout.Handle != 0)
                    {
                        DescriptorSet descriptorSet = CreateDescriptorSet(
                            boundPipeline,
                            _boundUniforms,
                            _boundTexture
                        );
                        _vk.CmdBindDescriptorSets(
                            _commandBuffer,
                            PipelineBindPoint.Graphics,
                            boundPipeline.Layout,
                            0,
                            1,
                            &descriptorSet,
                            0,
                            null
                        );
                    }
                    if (_hasBoundVertexBuffer)
                    {
                        Silk.NET.Vulkan.Buffer vertexBuffer = _boundVertexBuffer;
                        ulong offset = 0;
                        _vk.CmdBindVertexBuffers(_commandBuffer, 0, 1, &vertexBuffer, &offset);
                    }
                    if (_pendingIndexCount > 0 && _hasBoundIndexBuffer)
                    {
                        _vk.CmdBindIndexBuffer(
                            _commandBuffer,
                            _boundIndexBuffer,
                            0,
                            _boundIndexType
                        );
                        _vk.CmdDrawIndexed(
                            _commandBuffer,
                            (uint)_pendingIndexCount,
                            1,
                            (uint)_pendingIndexStart,
                            _pendingBaseVertex,
                            0
                        );
                    }
                    else
                    {
                        _vk.CmdDraw(
                            _commandBuffer,
                            (uint)_pendingVertexCount,
                            1,
                            (uint)_pendingStartVertex,
                            0
                        );
                    }
                }
                _vk.CmdEndRenderPass(_commandBuffer);
                Check(_vk.EndCommandBuffer(_commandBuffer), "end command buffer");
            }

            var renderFinishedInfo = new SemaphoreCreateInfo
            {
                SType = StructureType.SemaphoreCreateInfo,
            };
            Check(
                _vk.CreateSemaphore(
                    _device,
                    in renderFinishedInfo,
                    null,
                    out Silk.NET.Vulkan.Semaphore renderFinished
                ),
                "render semaphore"
            );
            try
            {
                CommandBuffer commandBufferLocal = _commandBuffer;
                var submit = new SubmitInfo
                {
                    SType = StructureType.SubmitInfo,
                    WaitSemaphoreCount = 1,
                    PWaitSemaphores = &available,
                    SignalSemaphoreCount = 1,
                    PSignalSemaphores = &renderFinished,
                    CommandBufferCount = 1,
                    PCommandBuffers = &commandBufferLocal,
                };
                Check(_vk.QueueSubmit(_queue, 1, &submit, default), "submit");
                if (_captureWindowReadback && _swapchainSupportsTransferSrc)
                {
                    _vk.QueueWaitIdle(_queue);
                    _lastWindowPixels = ReadSwapchainPixels(index);
                }
                SwapchainKHR swapchainLocal = _swapchain;
                var present = new PresentInfoKHR
                {
                    SType = StructureType.PresentInfoKhr,
                    WaitSemaphoreCount = 1,
                    PWaitSemaphores = &renderFinished,
                    SwapchainCount = 1,
                    PSwapchains = &swapchainLocal,
                    PImageIndices = &index,
                };
                Result presentResult = _swapchainApi.QueuePresent(_queue, in present);
                Check(presentResult, "present");
                _vk.QueueWaitIdle(_queue);
            }
            finally
            {
                _vk.DestroySemaphore(_device, renderFinished, null);
            }
        }
        finally
        {
            _vk.DestroySemaphore(_device, available, null);
            _clearRequested = false;
            _pendingVertexCount = 0;
            _pendingIndexCount = 0;
            _boundUniforms.Clear();
            _boundTexture = null;
            _frameOps.Clear();
            _usesOffscreenTarget = false;
        }
    }

    private unsafe void ReplayMultiPass(uint windowImageIndex)
    {
        RenderTargetHandle target = default;
        bool passOpen = false;
        uint passWidth = 0;
        uint passHeight = 0;
        Color clearColor = default;
        bool hasClearColor = false;
        float clearDepth = 1f;

        foreach (FrameOp operation in _frameOps)
        {
            if (operation is BindTargetOp bindTarget)
            {
                if (passOpen)
                {
                    _vk.CmdEndRenderPass(_commandBuffer);
                    passOpen = false;
                }
                target = bindTarget.Target;
                hasClearColor = false;
                clearDepth = 1f;
                continue;
            }
            if (operation is ClearColorOp clearColorOp)
            {
                clearColor = clearColorOp.Color;
                hasClearColor = true;
                continue;
            }
            if (operation is ClearDepthOp clearDepthOp)
            {
                clearDepth = clearDepthOp.Depth;
                continue;
            }
            if (operation is not DrawOp draw || draw.Pipeline is not { } pipeline)
                continue;

            if (!passOpen)
            {
                RenderPass renderPass;
                Framebuffer framebuffer;
                uint width;
                uint height;
                bool hasDepth;
                if (target.Id == 0)
                {
                    renderPass = _windowRenderPass;
                    framebuffer = _windowFramebuffers[windowImageIndex];
                    width = _extent.Width;
                    height = _extent.Height;
                    hasDepth = true;
                }
                else
                {
                    RenderTargetRecord record = _renderTargets[target.Id];
                    renderPass = record.RenderPass;
                    framebuffer = record.Framebuffer;
                    width = record.Width;
                    height = record.Height;
                    hasDepth = record.HasDepth;
                }
                ClearValue colorValue = new()
                {
                    Color = new ClearColorValue
                    {
                        Float32_0 = hasClearColor ? clearColor.R : 0f,
                        Float32_1 = hasClearColor ? clearColor.G : 0f,
                        Float32_2 = hasClearColor ? clearColor.B : 0f,
                        Float32_3 = hasClearColor ? clearColor.A : 1f,
                    },
                };
                ClearValue depthValue = new()
                {
                    DepthStencil = new ClearDepthStencilValue { Depth = clearDepth },
                };
                ClearValue[] clearValues = hasDepth ? [colorValue, depthValue] : [colorValue];
                fixed (ClearValue* clearValuePtr = clearValues)
                {
                    RenderPassBeginInfo start = new()
                    {
                        SType = StructureType.RenderPassBeginInfo,
                        RenderPass = renderPass,
                        Framebuffer = framebuffer,
                        RenderArea = new Rect2D
                        {
                            Offset = new Offset2D(0, 0),
                            Extent = new Extent2D(width, height),
                        },
                        ClearValueCount = (uint)clearValues.Length,
                        PClearValues = clearValuePtr,
                    };
                    _vk.CmdBeginRenderPass(_commandBuffer, &start, SubpassContents.Inline);
                }
                passOpen = true;
                passWidth = width;
                passHeight = height;
            }

            _vk.CmdBindPipeline(_commandBuffer, PipelineBindPoint.Graphics, pipeline.Pipeline);
            int viewportWidth = draw.ViewportWidth > 0 ? draw.ViewportWidth : (int)passWidth;
            int viewportHeight = draw.ViewportHeight > 0 ? draw.ViewportHeight : (int)passHeight;
            bool offscreen = target.Id != 0;
            var viewport = new Viewport
            {
                X = draw.ViewportX,
                Y = offscreen ? draw.ViewportY : passHeight - draw.ViewportY,
                Width = viewportWidth,
                Height = offscreen ? viewportHeight : -viewportHeight,
                MinDepth = 0,
                MaxDepth = 1,
            };
            var scissor = draw.HasScissor
                ? new Rect2D
                {
                    Offset = new Offset2D(
                        draw.ScissorX,
                        offscreen
                            ? draw.ScissorY
                            : (int)passHeight - (draw.ScissorY + draw.ScissorHeight)
                    ),
                    Extent = new Extent2D((uint)draw.ScissorWidth, (uint)draw.ScissorHeight),
                }
                : new Rect2D
                {
                    Offset = new Offset2D(0, 0),
                    Extent = new Extent2D(passWidth, passHeight),
                };
            _vk.CmdSetViewport(_commandBuffer, 0, 1, &viewport);
            _vk.CmdSetScissor(_commandBuffer, 0, 1, &scissor);
            if (pipeline.DescriptorSetLayout.Handle != 0)
            {
                DescriptorSet descriptorSet = CreateDescriptorSet(
                    pipeline,
                    draw.Uniforms,
                    draw.Texture
                );
                _vk.CmdBindDescriptorSets(
                    _commandBuffer,
                    PipelineBindPoint.Graphics,
                    pipeline.Layout,
                    0,
                    1,
                    &descriptorSet,
                    0,
                    null
                );
            }
            if (draw.HasVertexBuffer)
            {
                Silk.NET.Vulkan.Buffer vertexBuffer = draw.VertexBuffer;
                ulong offset = 0;
                _vk.CmdBindVertexBuffers(_commandBuffer, 0, 1, &vertexBuffer, &offset);
            }
            if (draw.Indexed && draw.HasIndexBuffer)
            {
                _vk.CmdBindIndexBuffer(_commandBuffer, draw.IndexBuffer, 0, draw.IndexType);
                _vk.CmdDrawIndexed(
                    _commandBuffer,
                    (uint)draw.Count,
                    1,
                    (uint)draw.Start,
                    draw.BaseVertex,
                    0
                );
            }
            else
            {
                _vk.CmdDraw(_commandBuffer, (uint)draw.Count, 1, (uint)draw.StartVertex, 0);
            }
        }
        if (passOpen)
            _vk.CmdEndRenderPass(_commandBuffer);
        Check(_vk.EndCommandBuffer(_commandBuffer), "end multipass command buffer");
    }

    public void WaitIdle()
    {
        if (!_disposed)
            _vk.QueueWaitIdle(_queue);
    }

    private Silk.NET.Vulkan.Semaphore CreateSemaphore(string what)
    {
        var info = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        Check(
            _vk.CreateSemaphore(_device, &info, null, out Silk.NET.Vulkan.Semaphore semaphore),
            what
        );
        return semaphore;
    }

    private (Result Result, uint Index) AcquireImage(Silk.NET.Vulkan.Semaphore semaphore)
    {
        while (true)
        {
            uint index = 0;
            Result result = _swapchainApi.AcquireNextImage(
                _device,
                _swapchain,
                16_000_000,
                semaphore,
                default,
                &index
            );
            if (result == Result.NotReady || result == Result.Timeout)
            {
                Thread.Yield();
                continue;
            }
            return (result, index);
        }
    }

    private void RecreateSwapchain(uint width, uint height)
    {
        SurfaceCapabilitiesKHR capabilities;
        Check(
            _surfaceApi.GetPhysicalDeviceSurfaceCapabilities(
                _physicalDevice,
                _surface,
                out capabilities
            ),
            "surface capabilities"
        );
        (uint W, uint H)? choice = SurfaceExtentPolicy.Select(
            (width, height),
            (capabilities.CurrentExtent.Width, capabilities.CurrentExtent.Height),
            (capabilities.MinImageExtent.Width, capabilities.MinImageExtent.Height),
            (capabilities.MaxImageExtent.Width, capabilities.MaxImageExtent.Height)
        );
        if (choice is null)
            return;
        uint imageCount = capabilities.MinImageCount + 1;
        if (capabilities.MaxImageCount > 0 && imageCount > capabilities.MaxImageCount)
            imageCount = capabilities.MaxImageCount;
        uint modeCount = 0;
        _surfaceApi.GetPhysicalDeviceSurfacePresentModes(
            _physicalDevice,
            _surface,
            ref modeCount,
            null
        );
        PresentModeKHR[] modes = new PresentModeKHR[modeCount];
        fixed (PresentModeKHR* modePointer = modes)
            _surfaceApi.GetPhysicalDeviceSurfacePresentModes(
                _physicalDevice,
                _surface,
                ref modeCount,
                modePointer
            );
        PresentModeKHR presentMode = modes.Contains(PresentModeKHR.FifoKhr)
            ? PresentModeKHR.FifoKhr
            : modes[0];
        ImageUsageFlags usage = ImageUsageFlags.ColorAttachmentBit;
        if (capabilities.SupportedUsageFlags.HasFlag(ImageUsageFlags.TransferDstBit))
            usage |= ImageUsageFlags.TransferDstBit;
        if (capabilities.SupportedUsageFlags.HasFlag(ImageUsageFlags.TransferSrcBit))
            usage |= ImageUsageFlags.TransferSrcBit;
        _swapchainSupportsTransferSrc = usage.HasFlag(ImageUsageFlags.TransferSrcBit);
        DestroyWindowAttachments();
        _swapchainApi.DestroySwapchain(_device, _swapchain, null);
        _swapchain = default;
        _extent = new Extent2D(choice.Value.W, choice.Value.H);
        SwapchainCreateInfoKHR swapchainCreateInfo = new()
        {
            SType = StructureType.SwapchainCreateInfoKhr,
            Surface = _surface,
            MinImageCount = imageCount,
            ImageFormat = _format,
            ImageColorSpace = ColorSpaceKHR.SpaceSrgbNonlinearKhr,
            ImageExtent = _extent,
            ImageArrayLayers = 1,
            ImageUsage = usage,
            ImageSharingMode = SharingMode.Exclusive,
            PreTransform = capabilities.CurrentTransform,
            CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr,
            PresentMode = presentMode,
            Clipped = true,
        };
        Check(
            _swapchainApi.CreateSwapchain(_device, in swapchainCreateInfo, null, out _swapchain),
            "swapchain recreate"
        );
        uint actualImages = 0;
        _swapchainApi.GetSwapchainImages(_device, _swapchain, ref actualImages, null);
        _images = new Silk.NET.Vulkan.Image[actualImages];
        fixed (Silk.NET.Vulkan.Image* imagePointer = _images)
            Check(
                _swapchainApi.GetSwapchainImages(
                    _device,
                    _swapchain,
                    ref actualImages,
                    imagePointer
                ),
                "swapchain images recreate"
            );
        CreateWindowAttachments();
    }

    private void CreateWindowAttachments()
    {
        _imageViews = new ImageView[_images.Length];
        for (int i = 0; i < _images.Length; i++)
        {
            ImageViewCreateInfo viewInfo = new()
            {
                SType = StructureType.ImageViewCreateInfo,
                Image = _images[i],
                ViewType = ImageViewType.Type2D,
                Format = _format,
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
            Check(
                _vk.CreateImageView(_device, in viewInfo, null, out _imageViews[i]),
                "swapchain image view"
            );
        }
        ImageCreateInfo depthImageInfo = new()
        {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = Format.D32Sfloat,
            Extent = new Extent3D(_extent.Width, _extent.Height, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = ImageUsageFlags.DepthStencilAttachmentBit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        Silk.NET.Vulkan.Image depthImage = default;
        DeviceMemory depthMemory = default;
        ImageView depthView = default;
        try
        {
            Check(
                _vk.CreateImage(_device, &depthImageInfo, null, out depthImage),
                "window depth image"
            );
            _vk.GetImageMemoryRequirements(
                _device,
                depthImage,
                out MemoryRequirements depthRequirements
            );
            _vk.GetPhysicalDeviceMemoryProperties(
                _physicalDevice,
                out PhysicalDeviceMemoryProperties memoryProperties
            );
            uint depthMemoryType = uint.MaxValue;
            for (uint i = 0; i < memoryProperties.MemoryTypeCount; i++)
            {
                if ((depthRequirements.MemoryTypeBits & (1u << (int)i)) == 0)
                    continue;
                if (
                    memoryProperties
                        .MemoryTypes[(int)i]
                        .PropertyFlags.HasFlag(MemoryPropertyFlags.DeviceLocalBit)
                )
                {
                    depthMemoryType = i;
                    break;
                }
            }
            if (depthMemoryType == uint.MaxValue)
                throw new RenderDeviceException(
                    "No device-local memory type for window depth attachment."
                );
            MemoryAllocateInfo depthAllocateInfo = new()
            {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = depthRequirements.Size,
                MemoryTypeIndex = depthMemoryType,
            };
            Check(
                _vk.AllocateMemory(_device, &depthAllocateInfo, null, out depthMemory),
                "window depth memory"
            );
            Check(
                _vk.BindImageMemory(_device, depthImage, depthMemory, 0),
                "bind window depth memory"
            );
            ImageViewCreateInfo depthViewInfo = new()
            {
                SType = StructureType.ImageViewCreateInfo,
                Image = depthImage,
                ViewType = ImageViewType.Type2D,
                Format = Format.D32Sfloat,
                SubresourceRange = new ImageSubresourceRange
                {
                    AspectMask = ImageAspectFlags.DepthBit,
                    BaseMipLevel = 0,
                    LevelCount = 1,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
            };
            Check(
                _vk.CreateImageView(_device, &depthViewInfo, null, out depthView),
                "window depth view"
            );
            _windowDepthImage = depthImage;
            _windowDepthMemory = depthMemory;
            _windowDepthView = depthView;
        }
        catch
        {
            if (depthView.Handle != 0)
                _vk.DestroyImageView(_device, depthView, null);
            if (depthMemory.Handle != 0)
                _vk.FreeMemory(_device, depthMemory, null);
            if (depthImage.Handle != 0)
                _vk.DestroyImage(_device, depthImage, null);
            throw;
        }
        AttachmentDescription[] attachments =
        [
            new()
            {
                Format = _format,
                Samples = SampleCountFlags.Count1Bit,
                LoadOp = AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.Store,
                StencilLoadOp = AttachmentLoadOp.DontCare,
                StencilStoreOp = AttachmentStoreOp.DontCare,
                InitialLayout = ImageLayout.Undefined,
                FinalLayout = ImageLayout.PresentSrcKhr,
            },
            new()
            {
                Format = Format.D32Sfloat,
                Samples = SampleCountFlags.Count1Bit,
                LoadOp = AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.DontCare,
                StencilLoadOp = AttachmentLoadOp.DontCare,
                StencilStoreOp = AttachmentStoreOp.DontCare,
                InitialLayout = ImageLayout.Undefined,
                FinalLayout = ImageLayout.DepthStencilAttachmentOptimal,
            },
        ];
        AttachmentReference reference = new()
        {
            Attachment = 0,
            Layout = ImageLayout.ColorAttachmentOptimal,
        };
        AttachmentReference depthReference = new()
        {
            Attachment = 1,
            Layout = ImageLayout.DepthStencilAttachmentOptimal,
        };
        SubpassDescription subpass = new()
        {
            PipelineBindPoint = PipelineBindPoint.Graphics,
            ColorAttachmentCount = 1,
            PColorAttachments = &reference,
            PDepthStencilAttachment = &depthReference,
        };
        fixed (AttachmentDescription* attachmentPtr = attachments)
        {
            RenderPassCreateInfo renderPassInfo = new()
            {
                SType = StructureType.RenderPassCreateInfo,
                AttachmentCount = (uint)attachments.Length,
                PAttachments = attachmentPtr,
                SubpassCount = 1,
                PSubpasses = &subpass,
            };
            Check(
                _vk.CreateRenderPass(_device, in renderPassInfo, null, out _windowRenderPass),
                "window render pass"
            );
        }
        _windowFramebuffers = new Framebuffer[_imageViews.Length];
        for (int i = 0; i < _imageViews.Length; i++)
        {
            ImageView[] framebufferViews = [_imageViews[i], _windowDepthView];
            fixed (ImageView* framebufferViewPtr = framebufferViews)
            {
                FramebufferCreateInfo framebufferInfo = new()
                {
                    SType = StructureType.FramebufferCreateInfo,
                    RenderPass = _windowRenderPass,
                    AttachmentCount = (uint)framebufferViews.Length,
                    PAttachments = framebufferViewPtr,
                    Width = _extent.Width,
                    Height = _extent.Height,
                    Layers = 1,
                };
                Check(
                    _vk.CreateFramebuffer(
                        _device,
                        in framebufferInfo,
                        null,
                        out _windowFramebuffers[i]
                    ),
                    "window framebuffer"
                );
            }
        }
    }

    private void DestroyWindowAttachments()
    {
        foreach (Framebuffer framebuffer in _windowFramebuffers)
            _vk.DestroyFramebuffer(_device, framebuffer, null);
        _windowFramebuffers = [];
        if (_windowRenderPass.Handle != 0)
        {
            _vk.DestroyRenderPass(_device, _windowRenderPass, null);
            _windowRenderPass = default;
        }
        foreach (ImageView view in _imageViews)
            _vk.DestroyImageView(_device, view, null);
        _imageViews = [];
        if (_windowDepthView.Handle != 0)
        {
            _vk.DestroyImageView(_device, _windowDepthView, null);
            _windowDepthView = default;
        }
        if (_windowDepthImage.Handle != 0)
        {
            _vk.DestroyImage(_device, _windowDepthImage, null);
            _windowDepthImage = default;
        }
        if (_windowDepthMemory.Handle != 0)
        {
            _vk.FreeMemory(_device, _windowDepthMemory, null);
            _windowDepthMemory = default;
        }
    }

    private void AllocateImage(
        in ImageCreateInfo info,
        out Silk.NET.Vulkan.Image image,
        out DeviceMemory memory
    )
    {
        ImageCreateInfo localInfo = info;
        Check(_vk.CreateImage(_device, &localInfo, null, out image), "image");
        memory = default;
        try
        {
            _vk.GetImageMemoryRequirements(_device, image, out MemoryRequirements requirements);
            _vk.GetPhysicalDeviceMemoryProperties(
                _physicalDevice,
                out PhysicalDeviceMemoryProperties properties
            );
            uint memoryType = uint.MaxValue;
            for (uint i = 0; i < properties.MemoryTypeCount; i++)
            {
                if ((requirements.MemoryTypeBits & (1u << (int)i)) == 0)
                    continue;
                if (
                    properties
                        .MemoryTypes[(int)i]
                        .PropertyFlags.HasFlag(MemoryPropertyFlags.DeviceLocalBit)
                )
                {
                    memoryType = i;
                    break;
                }
            }
            if (memoryType == uint.MaxValue)
                throw new RenderDeviceException("No device-local Vulkan memory type for image.");
            MemoryAllocateInfo allocateInfo = new()
            {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = memoryType,
            };
            Check(_vk.AllocateMemory(_device, &allocateInfo, null, out memory), "image memory");
            Check(_vk.BindImageMemory(_device, image, memory, 0), "bind image memory");
        }
        catch
        {
            if (memory.Handle != 0)
                _vk.FreeMemory(_device, memory, null);
            _vk.DestroyImage(_device, image, null);
            memory = default;
            image = default;
            throw;
        }
    }

    public RenderTargetHandle CreateRenderTarget(in RenderTargetDesc desc)
    {
        if (
            desc.ColorFormat is not (TextureFormat.RGBA32 or TextureFormat.RGBA16F)
            || desc.SampleCount != 1
            || desc.Width <= 0
            || desc.Height <= 0
        )
            throw new NotSupportedException(
                "Vulkan offscreen target currently supports single-sample RGBA32/RGBA16F with positive dimensions."
            );
        if (
            desc.ColorFormat == TextureFormat.RGBA16F
            && desc.ColorSpace != TextureColorSpace.Linear
        )
            throw new NotSupportedException("RGBA16F render targets require Linear color space.");
        Format colorFormat =
            desc.ColorFormat == TextureFormat.RGBA16F ? Format.R16G16B16A16Sfloat
            : desc.ColorSpace == TextureColorSpace.SRGB ? Format.R8G8B8A8Srgb
            : Format.R8G8B8A8Unorm;
        ImageCreateInfo colorInfo = new()
        {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = colorFormat,
            Extent = new Extent3D((uint)desc.Width, (uint)desc.Height, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage =
                ImageUsageFlags.ColorAttachmentBit
                | ImageUsageFlags.SampledBit
                | ImageUsageFlags.TransferSrcBit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        AllocateImage(
            in colorInfo,
            out Silk.NET.Vulkan.Image colorImage,
            out DeviceMemory colorMemory
        );
        ImageView colorView = default;
        Sampler sampler = default;
        Silk.NET.Vulkan.Image depthImage = default;
        DeviceMemory depthMemory = default;
        ImageView depthView = default;
        RenderPass renderPass = default;
        Framebuffer framebuffer = default;
        try
        {
            ImageViewCreateInfo colorViewInfo = new()
            {
                SType = StructureType.ImageViewCreateInfo,
                Image = colorImage,
                ViewType = ImageViewType.Type2D,
                Format = colorFormat,
                SubresourceRange = new ImageSubresourceRange
                {
                    AspectMask = ImageAspectFlags.ColorBit,
                    BaseMipLevel = 0,
                    LevelCount = 1,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
            };
            Check(
                _vk.CreateImageView(_device, &colorViewInfo, null, &colorView),
                "render target color view"
            );
            SamplerCreateInfo samplerInfo = new()
            {
                SType = StructureType.SamplerCreateInfo,
                MagFilter = Filter.Linear,
                MinFilter = Filter.Linear,
                AddressModeU = SamplerAddressMode.ClampToEdge,
                AddressModeV = SamplerAddressMode.ClampToEdge,
                AddressModeW = SamplerAddressMode.ClampToEdge,
                MaxAnisotropy = 1f,
                MaxLod = 1f,
            };
            Check(
                _vk.CreateSampler(_device, &samplerInfo, null, &sampler),
                "render target sampler"
            );
            if (desc.HasDepth)
            {
                ImageCreateInfo depthInfo = new()
                {
                    SType = StructureType.ImageCreateInfo,
                    ImageType = ImageType.Type2D,
                    Format = Format.D32Sfloat,
                    Extent = new Extent3D((uint)desc.Width, (uint)desc.Height, 1),
                    MipLevels = 1,
                    ArrayLayers = 1,
                    Samples = SampleCountFlags.Count1Bit,
                    Tiling = ImageTiling.Optimal,
                    Usage = ImageUsageFlags.DepthStencilAttachmentBit,
                    SharingMode = SharingMode.Exclusive,
                    InitialLayout = ImageLayout.Undefined,
                };
                AllocateImage(in depthInfo, out depthImage, out depthMemory);
                ImageViewCreateInfo depthViewInfo = new()
                {
                    SType = StructureType.ImageViewCreateInfo,
                    Image = depthImage,
                    ViewType = ImageViewType.Type2D,
                    Format = Format.D32Sfloat,
                    SubresourceRange = new ImageSubresourceRange
                    {
                        AspectMask = ImageAspectFlags.DepthBit,
                        BaseMipLevel = 0,
                        LevelCount = 1,
                        BaseArrayLayer = 0,
                        LayerCount = 1,
                    },
                };
                Check(
                    _vk.CreateImageView(_device, &depthViewInfo, null, &depthView),
                    "render target depth view"
                );
            }
            AttachmentDescription colorAttachment = new()
            {
                Format = colorFormat,
                Samples = SampleCountFlags.Count1Bit,
                LoadOp = AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.Store,
                StencilLoadOp = AttachmentLoadOp.DontCare,
                StencilStoreOp = AttachmentStoreOp.DontCare,
                InitialLayout = ImageLayout.Undefined,
                FinalLayout = ImageLayout.ShaderReadOnlyOptimal,
            };
            AttachmentDescription[] attachments = desc.HasDepth
                ?
                [
                    colorAttachment,
                    new AttachmentDescription
                    {
                        Format = Format.D32Sfloat,
                        Samples = SampleCountFlags.Count1Bit,
                        LoadOp = AttachmentLoadOp.Clear,
                        StoreOp = AttachmentStoreOp.DontCare,
                        StencilLoadOp = AttachmentLoadOp.DontCare,
                        StencilStoreOp = AttachmentStoreOp.DontCare,
                        InitialLayout = ImageLayout.Undefined,
                        FinalLayout = ImageLayout.DepthStencilAttachmentOptimal,
                    },
                ]
                : [colorAttachment];
            AttachmentReference colorReference = new()
            {
                Attachment = 0,
                Layout = ImageLayout.ColorAttachmentOptimal,
            };
            AttachmentReference depthReference = new()
            {
                Attachment = 1,
                Layout = ImageLayout.DepthStencilAttachmentOptimal,
            };
            AttachmentReference* depthReferencePtr = desc.HasDepth ? &depthReference : null;
            SubpassDescription subpass = new()
            {
                PipelineBindPoint = PipelineBindPoint.Graphics,
                ColorAttachmentCount = 1,
                PColorAttachments = &colorReference,
                PDepthStencilAttachment = depthReferencePtr,
            };
            fixed (AttachmentDescription* attachmentPtr = attachments)
            {
                RenderPassCreateInfo renderPassInfo = new()
                {
                    SType = StructureType.RenderPassCreateInfo,
                    AttachmentCount = (uint)attachments.Length,
                    PAttachments = attachmentPtr,
                    SubpassCount = 1,
                    PSubpasses = &subpass,
                };
                Check(
                    _vk.CreateRenderPass(_device, &renderPassInfo, null, &renderPass),
                    "render target render pass"
                );
            }
            ImageView[] views = desc.HasDepth ? [colorView, depthView] : [colorView];
            fixed (ImageView* viewPtr = views)
            {
                FramebufferCreateInfo framebufferInfo = new()
                {
                    SType = StructureType.FramebufferCreateInfo,
                    RenderPass = renderPass,
                    AttachmentCount = (uint)views.Length,
                    PAttachments = viewPtr,
                    Width = (uint)desc.Width,
                    Height = (uint)desc.Height,
                    Layers = 1,
                };
                Check(
                    _vk.CreateFramebuffer(_device, &framebufferInfo, null, &framebuffer),
                    "render target framebuffer"
                );
            }
            RenderTargetHandle handle = new(++_nextResourceId);
            _renderTargets.Add(
                handle.Id,
                new RenderTargetRecord(
                    colorImage,
                    colorMemory,
                    colorView,
                    sampler,
                    depthImage,
                    depthMemory,
                    depthView,
                    desc.HasDepth,
                    renderPass,
                    framebuffer,
                    (uint)desc.Width,
                    (uint)desc.Height,
                    desc.ColorFormat
                )
            );
            return handle;
        }
        catch
        {
            if (framebuffer.Handle != 0)
                _vk.DestroyFramebuffer(_device, framebuffer, null);
            if (renderPass.Handle != 0)
                _vk.DestroyRenderPass(_device, renderPass, null);
            if (depthView.Handle != 0)
                _vk.DestroyImageView(_device, depthView, null);
            if (depthMemory.Handle != 0)
                _vk.FreeMemory(_device, depthMemory, null);
            if (depthImage.Handle != 0)
                _vk.DestroyImage(_device, depthImage, null);
            if (sampler.Handle != 0)
                _vk.DestroySampler(_device, sampler, null);
            if (colorView.Handle != 0)
                _vk.DestroyImageView(_device, colorView, null);
            _vk.FreeMemory(_device, colorMemory, null);
            _vk.DestroyImage(_device, colorImage, null);
            throw;
        }
    }

    public void DestroyRenderTarget(RenderTargetHandle target)
    {
        if (!_renderTargets.Remove(target.Id, out RenderTargetRecord record))
            return;
        foreach (
            uint textureId in _textures
                .Where(pair =>
                    !pair.Value.Owned && pair.Value.View.Handle == record.ColorView.Handle
                )
                .Select(static pair => pair.Key)
                .ToArray()
        )
            _textures.Remove(textureId);
        _vk.DestroyFramebuffer(_device, record.Framebuffer, null);
        _vk.DestroyRenderPass(_device, record.RenderPass, null);
        _vk.DestroySampler(_device, record.Sampler, null);
        _vk.DestroyImageView(_device, record.ColorView, null);
        _vk.DestroyImage(_device, record.ColorImage, null);
        _vk.FreeMemory(_device, record.ColorMemory, null);
        if (record.HasDepth)
        {
            _vk.DestroyImageView(_device, record.DepthView, null);
            _vk.DestroyImage(_device, record.DepthImage, null);
            _vk.FreeMemory(_device, record.DepthMemory, null);
        }
    }

    public TextureHandle GetRenderTargetColorTexture(RenderTargetHandle target)
    {
        if (!_renderTargets.TryGetValue(target.Id, out RenderTargetRecord record))
            throw new ArgumentException(
                $"Unknown render target handle {target.Id}.",
                nameof(target)
            );
        TextureHandle handle = new(++_nextResourceId);
        _textures.Add(
            handle.Id,
            new TextureRecord(
                record.ColorImage,
                default,
                record.ColorView,
                record.Sampler,
                (int)record.Width,
                (int)record.Height,
                false
            )
        );
        return handle;
    }

    private unsafe byte[] ReadSwapchainPixels(uint imageIndex)
    {
        int width = (int)_extent.Width;
        int height = (int)_extent.Height;
        int size = width * height * 4;
        BufferHandle staging = CreateBuffer(new BufferDesc(size, BufferUsage.Vertex));
        try
        {
            BufferRecord stagingRecord = _buffers[staging.Id];
            _vk.QueueWaitIdle(_queue);
            Check(
                _vk.ResetCommandBuffer(_commandBuffer, 0),
                "reset window readback command buffer"
            );
            CommandBufferBeginInfo beginInfo = new()
            {
                SType = StructureType.CommandBufferBeginInfo,
            };
            Check(_vk.BeginCommandBuffer(_commandBuffer, &beginInfo), "begin window readback");
            ImageSubresourceRange range = new()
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
                OldLayout = ImageLayout.PresentSrcKhr,
                NewLayout = ImageLayout.TransferSrcOptimal,
                SrcQueueFamilyIndex = uint.MaxValue,
                DstQueueFamilyIndex = uint.MaxValue,
                Image = _images[imageIndex],
                SubresourceRange = range,
                SrcAccessMask = 0,
                DstAccessMask = AccessFlags.TransferReadBit,
            };
            _vk.CmdPipelineBarrier(
                _commandBuffer,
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
            BufferImageCopy copy = new()
            {
                BufferOffset = 0,
                BufferRowLength = 0,
                BufferImageHeight = 0,
                ImageSubresource = new ImageSubresourceLayers
                {
                    AspectMask = ImageAspectFlags.ColorBit,
                    MipLevel = 0,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
                ImageOffset = new Offset3D(0, 0, 0),
                ImageExtent = new Extent3D((uint)width, (uint)height, 1),
            };
            _vk.CmdCopyImageToBuffer(
                _commandBuffer,
                _images[imageIndex],
                ImageLayout.TransferSrcOptimal,
                stagingRecord.Buffer,
                1,
                &copy
            );
            ImageMemoryBarrier backToPresent = new()
            {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.TransferSrcOptimal,
                NewLayout = ImageLayout.PresentSrcKhr,
                SrcQueueFamilyIndex = uint.MaxValue,
                DstQueueFamilyIndex = uint.MaxValue,
                Image = _images[imageIndex],
                SubresourceRange = range,
                SrcAccessMask = AccessFlags.TransferReadBit,
                DstAccessMask = 0,
            };
            _vk.CmdPipelineBarrier(
                _commandBuffer,
                PipelineStageFlags.TransferBit,
                PipelineStageFlags.BottomOfPipeBit,
                0,
                0,
                null,
                0,
                null,
                1,
                &backToPresent
            );
            Check(_vk.EndCommandBuffer(_commandBuffer), "end window readback");
            CommandBuffer commandBuffer = _commandBuffer;
            SubmitInfo submit = new()
            {
                SType = StructureType.SubmitInfo,
                CommandBufferCount = 1,
                PCommandBuffers = &commandBuffer,
            };
            Check(_vk.QueueSubmit(_queue, 1, &submit, default), "submit window readback");
            Check(_vk.QueueWaitIdle(_queue), "wait window readback");
            void* mapped;
            Check(
                _vk.MapMemory(_device, stagingRecord.Memory, 0, (nuint)size, 0, &mapped),
                "map window readback"
            );
            try
            {
                byte[] result = new byte[size];
                new ReadOnlySpan<byte>(mapped, size).CopyTo(result);
                if (_format is Format.B8G8R8A8Unorm or Format.B8G8R8A8Srgb)
                {
                    for (int i = 0; i < result.Length; i += 4)
                        (result[i], result[i + 2]) = (result[i + 2], result[i]);
                }
                return result;
            }
            finally
            {
                _vk.UnmapMemory(_device, stagingRecord.Memory);
            }
        }
        finally
        {
            DestroyBuffer(staging);
        }
    }

    internal byte[] ReadRenderTargetPixels(RenderTargetHandle target)
    {
        if (!_renderTargets.TryGetValue(target.Id, out RenderTargetRecord record))
            throw new ArgumentException(
                $"Unknown render target handle {target.Id}.",
                nameof(target)
            );
        int width = (int)record.Width;
        int height = (int)record.Height;
        int bytesPerPixel = record.Format == TextureFormat.RGBA16F ? 8 : 4;
        int size = width * height * bytesPerPixel;
        BufferHandle staging = CreateBuffer(new BufferDesc(size, BufferUsage.Vertex));
        try
        {
            BufferRecord stagingRecord = _buffers[staging.Id];
            _vk.QueueWaitIdle(_queue);
            Check(_vk.ResetCommandBuffer(_commandBuffer, 0), "reset readback command buffer");
            CommandBufferBeginInfo beginInfo = new()
            {
                SType = StructureType.CommandBufferBeginInfo,
            };
            Check(_vk.BeginCommandBuffer(_commandBuffer, &beginInfo), "begin readback");
            ImageSubresourceRange range = new()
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
                OldLayout = ImageLayout.ShaderReadOnlyOptimal,
                NewLayout = ImageLayout.TransferSrcOptimal,
                SrcQueueFamilyIndex = uint.MaxValue,
                DstQueueFamilyIndex = uint.MaxValue,
                Image = record.ColorImage,
                SubresourceRange = range,
                SrcAccessMask = 0,
                DstAccessMask = AccessFlags.TransferReadBit,
            };
            _vk.CmdPipelineBarrier(
                _commandBuffer,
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
            BufferImageCopy copy = new()
            {
                BufferOffset = 0,
                BufferRowLength = 0,
                BufferImageHeight = 0,
                ImageSubresource = new ImageSubresourceLayers
                {
                    AspectMask = ImageAspectFlags.ColorBit,
                    MipLevel = 0,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
                ImageOffset = new Offset3D(0, 0, 0),
                ImageExtent = new Extent3D((uint)width, (uint)height, 1),
            };
            _vk.CmdCopyImageToBuffer(
                _commandBuffer,
                record.ColorImage,
                ImageLayout.TransferSrcOptimal,
                stagingRecord.Buffer,
                1,
                &copy
            );
            ImageMemoryBarrier backToShader = new()
            {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.TransferSrcOptimal,
                NewLayout = ImageLayout.ShaderReadOnlyOptimal,
                SrcQueueFamilyIndex = uint.MaxValue,
                DstQueueFamilyIndex = uint.MaxValue,
                Image = record.ColorImage,
                SubresourceRange = range,
                SrcAccessMask = AccessFlags.TransferReadBit,
                DstAccessMask = AccessFlags.ShaderReadBit,
            };
            _vk.CmdPipelineBarrier(
                _commandBuffer,
                PipelineStageFlags.TransferBit,
                PipelineStageFlags.FragmentShaderBit,
                0,
                0,
                null,
                0,
                null,
                1,
                &backToShader
            );
            Check(_vk.EndCommandBuffer(_commandBuffer), "end readback");
            CommandBuffer commandBuffer = _commandBuffer;
            SubmitInfo submit = new()
            {
                SType = StructureType.SubmitInfo,
                CommandBufferCount = 1,
                PCommandBuffers = &commandBuffer,
            };
            Check(_vk.QueueSubmit(_queue, 1, &submit, default), "submit readback");
            Check(_vk.QueueWaitIdle(_queue), "wait readback");
            void* mapped;
            Check(
                _vk.MapMemory(_device, stagingRecord.Memory, 0, (nuint)size, 0, &mapped),
                "map readback"
            );
            try
            {
                byte[] result = new byte[size];
                int rowBytes = width * bytesPerPixel;
                for (int y = 0; y < height; y++)
                {
                    new ReadOnlySpan<byte>(
                        (byte*)mapped + (height - 1 - y) * rowBytes,
                        rowBytes
                    ).CopyTo(result.AsSpan(y * rowBytes, rowBytes));
                }
                return result;
            }
            finally
            {
                _vk.UnmapMemory(_device, stagingRecord.Memory);
            }
        }
        finally
        {
            DestroyBuffer(staging);
        }
    }

    public void SetScissor(int x, int y, int w, int h)
    {
        _scissorX = x;
        _scissorY = y;
        _scissorWidth = w;
        _scissorHeight = h;
        _hasScissor = true;
    }

    public void ClearDepth(float depth)
    {
        _pendingClearDepth = depth;
        _frameOps.Add(new ClearDepthOp(depth));
    }

    public BufferHandle CreateBuffer(in BufferDesc desc)
    {
        if (desc.SizeBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(desc));
        BufferUsageFlags usage = desc.Usage switch
        {
            BufferUsage.Vertex => BufferUsageFlags.VertexBufferBit
                | BufferUsageFlags.TransferDstBit,
            BufferUsage.Index => BufferUsageFlags.IndexBufferBit | BufferUsageFlags.TransferDstBit,
            BufferUsage.Uniform => BufferUsageFlags.UniformBufferBit
                | BufferUsageFlags.TransferDstBit,
            _ => throw new NotSupportedException($"Unsupported buffer usage {desc.Usage}."),
        };
        BufferCreateInfo createInfo = new()
        {
            SType = StructureType.BufferCreateInfo,
            Size = (ulong)desc.SizeBytes,
            Usage = usage,
            SharingMode = SharingMode.Exclusive,
        };
        Check(
            _vk.CreateBuffer(_device, in createInfo, null, out Silk.NET.Vulkan.Buffer buffer),
            "buffer"
        );
        DeviceMemory memory = default;
        bool memoryAllocated = false;
        try
        {
            _vk.GetBufferMemoryRequirements(_device, buffer, out MemoryRequirements requirements);
            _vk.GetPhysicalDeviceMemoryProperties(
                _physicalDevice,
                out PhysicalDeviceMemoryProperties properties
            );
            uint memoryType = uint.MaxValue;
            for (uint i = 0; i < properties.MemoryTypeCount; i++)
            {
                if ((requirements.MemoryTypeBits & (1u << (int)i)) == 0)
                    continue;
                MemoryPropertyFlags flags = properties.MemoryTypes[(int)i].PropertyFlags;
                if (
                    flags.HasFlag(MemoryPropertyFlags.HostVisibleBit)
                    && flags.HasFlag(MemoryPropertyFlags.HostCoherentBit)
                )
                {
                    memoryType = i;
                    break;
                }
            }
            if (memoryType == uint.MaxValue)
                throw new RenderDeviceException(
                    "No host-visible coherent Vulkan memory type is available."
                );
            MemoryAllocateInfo allocateInfo = new()
            {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = memoryType,
            };
            Check(_vk.AllocateMemory(_device, in allocateInfo, null, out memory), "buffer memory");
            memoryAllocated = true;
            Check(_vk.BindBufferMemory(_device, buffer, memory, 0), "bind buffer memory");
            BufferHandle handle = new(++_nextResourceId);
            _buffers.Add(handle.Id, new BufferRecord(buffer, memory, (ulong)desc.SizeBytes));
            return handle;
        }
        catch
        {
            if (memoryAllocated)
                _vk.FreeMemory(_device, memory, null);
            _vk.DestroyBuffer(_device, buffer, null);
            throw;
        }
    }

    public void UpdateBuffer(BufferHandle buffer, ReadOnlySpan<byte> data, int offsetBytes = 0)
    {
        if (!_buffers.TryGetValue(buffer.Id, out BufferRecord record))
            throw new ArgumentException($"Unknown buffer handle {buffer.Id}.", nameof(buffer));
        if (offsetBytes < 0 || (ulong)offsetBytes + (ulong)data.Length > record.Size)
            throw new ArgumentOutOfRangeException(nameof(data));
        void* mapped;
        Check(
            _vk.MapMemory(_device, record.Memory, 0, (nuint)record.Size, 0, &mapped),
            "map buffer"
        );
        try
        {
            data.CopyTo(new Span<byte>((byte*)mapped + offsetBytes, data.Length));
        }
        finally
        {
            _vk.UnmapMemory(_device, record.Memory);
        }
    }

    public void DestroyBuffer(BufferHandle buffer)
    {
        if (!_buffers.Remove(buffer.Id, out BufferRecord record))
            return;
        _vk.DestroyBuffer(_device, record.Buffer, null);
        _vk.FreeMemory(_device, record.Memory, null);
    }

    public void BindVertexBuffer(BufferHandle buffer, uint stride) =>
        BindVertexBuffer(buffer, stride, VertexLayout.Position2);

    public void BindVertexBuffer(BufferHandle buffer, uint stride, VertexLayout layout)
    {
        if (!_buffers.TryGetValue(buffer.Id, out BufferRecord record))
            throw new ArgumentException(
                $"Unknown vertex buffer handle {buffer.Id}.",
                nameof(buffer)
            );
        _boundVertexBuffer = record.Buffer;
        _hasBoundVertexBuffer = true;
    }

    public void BindIndexBuffer(BufferHandle buffer, IndexFormat format)
    {
        if (!_buffers.TryGetValue(buffer.Id, out BufferRecord record))
            throw new ArgumentException(
                $"Unknown index buffer handle {buffer.Id}.",
                nameof(buffer)
            );
        _boundIndexBuffer = record.Buffer;
        _hasBoundIndexBuffer = true;
        _boundIndexType = format == IndexFormat.UInt32 ? IndexType.Uint32 : IndexType.Uint16;
    }

    public TextureHandle CreateTexture(int width, int height, ReadOnlySpan<byte> rgbaPixels) =>
        CreateTexture(
            new TextureDesc(
                width,
                height,
                TextureFormat.RGBA32,
                TextureColorSpace.SRGB,
                1,
                rgbaPixels.ToArray()
            )
        );

    public TextureHandle CreateTexture(in TextureDesc desc)
    {
        if (desc.Format != TextureFormat.RGBA32 || desc.MipCount != 1)
            throw new NotSupportedException(
                "Vulkan texture path currently supports single-mip RGBA32 only."
            );
        if (desc.Width <= 0 || desc.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(desc));
        int expectedBytes = desc.Width * desc.Height * 4;
        if (desc.Data.Length != expectedBytes)
            throw new ArgumentException(
                "Texture pixel data length does not match RGBA32 dimensions.",
                nameof(desc)
            );
        Format format =
            desc.ColorSpace == TextureColorSpace.SRGB ? Format.R8G8B8A8Srgb : Format.R8G8B8A8Unorm;
        ImageCreateInfo imageInfo = new()
        {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = format,
            Extent = new Extent3D((uint)desc.Width, (uint)desc.Height, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Linear,
            Usage = ImageUsageFlags.SampledBit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        Check(
            _vk.CreateImage(_device, &imageInfo, null, out Silk.NET.Vulkan.Image image),
            "texture image"
        );
        DeviceMemory memory = default;
        bool memoryAllocated = false;
        ImageView view = default;
        Sampler sampler = default;
        try
        {
            _vk.GetImageMemoryRequirements(_device, image, out MemoryRequirements requirements);
            _vk.GetPhysicalDeviceMemoryProperties(
                _physicalDevice,
                out PhysicalDeviceMemoryProperties properties
            );
            uint memoryType = uint.MaxValue;
            for (uint i = 0; i < properties.MemoryTypeCount; i++)
            {
                if ((requirements.MemoryTypeBits & (1u << (int)i)) == 0)
                    continue;
                MemoryPropertyFlags flags = properties.MemoryTypes[(int)i].PropertyFlags;
                if (
                    flags.HasFlag(MemoryPropertyFlags.HostVisibleBit)
                    && flags.HasFlag(MemoryPropertyFlags.HostCoherentBit)
                )
                {
                    memoryType = i;
                    break;
                }
            }
            if (memoryType == uint.MaxValue)
                throw new RenderDeviceException(
                    "No host-visible coherent Vulkan memory type for texture upload."
                );
            MemoryAllocateInfo allocateInfo = new()
            {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size,
                MemoryTypeIndex = memoryType,
            };
            Check(_vk.AllocateMemory(_device, &allocateInfo, null, &memory), "texture memory");
            memoryAllocated = true;
            Check(_vk.BindImageMemory(_device, image, memory, 0), "bind texture memory");
            ImageSubresource subresource = new()
            {
                AspectMask = ImageAspectFlags.ColorBit,
                MipLevel = 0,
                ArrayLayer = 0,
            };
            _vk.GetImageSubresourceLayout(
                _device,
                image,
                &subresource,
                out SubresourceLayout layout
            );
            void* mapped;
            Check(_vk.MapMemory(_device, memory, 0, requirements.Size, 0, &mapped), "map texture");
            try
            {
                ReadOnlySpan<byte> source = desc.Data.Span;
                int rowBytes = desc.Width * 4;
                for (int y = 0; y < desc.Height; y++)
                {
                    source
                        .Slice(y * rowBytes, rowBytes)
                        .CopyTo(
                            new Span<byte>(
                                (byte*)mapped + (long)(layout.Offset + (ulong)y * layout.RowPitch),
                                rowBytes
                            )
                        );
                }
            }
            finally
            {
                _vk.UnmapMemory(_device, memory);
            }
            ImageViewCreateInfo viewInfo = new()
            {
                SType = StructureType.ImageViewCreateInfo,
                Image = image,
                ViewType = ImageViewType.Type2D,
                Format = format,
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
            Check(_vk.CreateImageView(_device, &viewInfo, null, &view), "texture view");
            SamplerCreateInfo samplerInfo = new()
            {
                SType = StructureType.SamplerCreateInfo,
                MagFilter = Filter.Linear,
                MinFilter = Filter.Linear,
                AddressModeU = SamplerAddressMode.ClampToEdge,
                AddressModeV = SamplerAddressMode.ClampToEdge,
                AddressModeW = SamplerAddressMode.ClampToEdge,
                MaxAnisotropy = 1f,
                MaxLod = 1f,
            };
            Check(_vk.CreateSampler(_device, &samplerInfo, null, &sampler), "sampler");
            Check(_vk.ResetCommandBuffer(_commandBuffer, 0), "reset texture upload command buffer");
            CommandBufferBeginInfo beginInfo = new()
            {
                SType = StructureType.CommandBufferBeginInfo,
            };
            Check(_vk.BeginCommandBuffer(_commandBuffer, &beginInfo), "begin texture upload");
            ImageMemoryBarrier barrier = new()
            {
                SType = StructureType.ImageMemoryBarrier,
                OldLayout = ImageLayout.Undefined,
                NewLayout = ImageLayout.ShaderReadOnlyOptimal,
                SrcQueueFamilyIndex = uint.MaxValue,
                DstQueueFamilyIndex = uint.MaxValue,
                Image = image,
                SubresourceRange = viewInfo.SubresourceRange,
                SrcAccessMask = 0,
                DstAccessMask = AccessFlags.ShaderReadBit,
            };
            _vk.CmdPipelineBarrier(
                _commandBuffer,
                PipelineStageFlags.TopOfPipeBit,
                PipelineStageFlags.FragmentShaderBit,
                0,
                0,
                null,
                0,
                null,
                1,
                &barrier
            );
            Check(_vk.EndCommandBuffer(_commandBuffer), "end texture upload");
            CommandBuffer commandBuffer = _commandBuffer;
            SubmitInfo submitInfo = new()
            {
                SType = StructureType.SubmitInfo,
                CommandBufferCount = 1,
                PCommandBuffers = &commandBuffer,
            };
            Check(_vk.QueueSubmit(_queue, 1, &submitInfo, default), "submit texture layout");
            Check(_vk.QueueWaitIdle(_queue), "wait texture upload");
            TextureHandle handle = new(++_nextResourceId);
            _textures.Add(
                handle.Id,
                new TextureRecord(image, memory, view, sampler, desc.Width, desc.Height, true)
            );
            return handle;
        }
        catch
        {
            if (sampler.Handle != 0)
                _vk.DestroySampler(_device, sampler, null);
            if (view.Handle != 0)
                _vk.DestroyImageView(_device, view, null);
            if (memoryAllocated)
                _vk.FreeMemory(_device, memory, null);
            _vk.DestroyImage(_device, image, null);
            throw;
        }
    }

    public void BindTexture(uint slot, TextureHandle texture)
    {
        if (slot != 0)
            throw new NotSupportedException(
                "Vulkan pipeline currently supports texture slot 0 only."
            );
        if (!_textures.TryGetValue(texture.Id, out TextureRecord record))
            throw new ArgumentException($"Unknown texture handle {texture.Id}.", nameof(texture));
        _boundTexture = record;
    }

    public void BindConstantBuffer(
        ushort binding,
        BufferHandle buffer,
        uint offsetBytes,
        uint sizeBytes
    )
    {
        if (!_buffers.TryGetValue(buffer.Id, out BufferRecord record))
            throw new ArgumentException(
                $"Unknown uniform buffer handle {buffer.Id}.",
                nameof(buffer)
            );
        if ((ulong)offsetBytes + sizeBytes > record.Size)
            throw new ArgumentOutOfRangeException(nameof(sizeBytes));
        _boundUniforms[binding] = (record.Buffer, offsetBytes, sizeBytes);
    }

    public ShaderHandle CreateShader(in ShaderDesc desc)
    {
        if (desc.VulkanSpirV.IsEmpty)
            throw new ShaderCompileException(
                "Shader has no Vulkan SPIR-V artifact; select a Vulkan-targeted import."
            );
        fixed (byte* code = desc.VulkanSpirV.Span)
        {
            ShaderModuleCreateInfo info = new()
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)desc.VulkanSpirV.Length,
                PCode = (uint*)code,
            };
            Check(
                _vk.CreateShaderModule(_device, in info, null, out ShaderModule module),
                "shader module"
            );
            ShaderHandle handle = new(++_nextResourceId);
            _shaders.Add(handle.Id, new ShaderRecord(module, desc.VertexEntry, desc.FragmentEntry));
            return handle;
        }
    }

    public PipelineStateHandle CreatePipelineState(in PipelineStateDesc desc)
    {
        if (!_shaders.TryGetValue(desc.Shader.Id, out ShaderRecord shader))
            throw new ArgumentException($"Unknown shader handle {desc.Shader.Id}.", nameof(desc));

        byte[] vertexName = [.. Encoding.UTF8.GetBytes(shader.VertexEntry), 0];
        byte[] fragmentName = [.. Encoding.UTF8.GetBytes(shader.FragmentEntry), 0];
        UniformBinding[] uniformBindings = new UniformBinding[desc.ConstantBlocks.Length];
        for (int i = 0; i < desc.ConstantBlocks.Length; i++)
            uniformBindings[i] = new UniformBinding(
                desc.ConstantBlocks.Span[i].Binding,
                (uint)desc.ConstantBlocks.Span[i].SizeBytes
            );
        DescriptorSetLayoutBinding[] descriptorBindings = new DescriptorSetLayoutBinding[
            desc.ConstantBlocks.Length + 1
        ];
        for (int i = 0; i < desc.ConstantBlocks.Length; i++)
        {
            descriptorBindings[i] = new DescriptorSetLayoutBinding
            {
                Binding = desc.ConstantBlocks.Span[i].Binding,
                DescriptorType = DescriptorType.UniformBuffer,
                DescriptorCount = 1,
                StageFlags = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
            };
        }
        bool hasBindingOne = false;
        for (int i = 0; i < desc.ConstantBlocks.Length; i++)
            hasBindingOne |= desc.ConstantBlocks.Span[i].Binding == 1;
        int descriptorBindingCount = desc.ConstantBlocks.Length;
        if (desc.ConstantBlocks.Length > 0 && !hasBindingOne)
        {
            descriptorBindings[descriptorBindingCount++] = new DescriptorSetLayoutBinding
            {
                Binding = 1,
                DescriptorType = DescriptorType.CombinedImageSampler,
                DescriptorCount = 1,
                StageFlags = ShaderStageFlags.FragmentBit,
            };
        }
        Pipeline pipeline;
        PipelineLayout pipelineLayout;
        DescriptorSetLayout descriptorSetLayout = default;
        RenderPass targetRenderPass = _windowRenderPass;
        if (desc.Target.Id != 0)
        {
            if (!_renderTargets.TryGetValue(desc.Target.Id, out RenderTargetRecord targetRecord))
                throw new ArgumentException(
                    $"Unknown render target handle {desc.Target.Id}.",
                    nameof(desc)
                );
            targetRenderPass = targetRecord.RenderPass;
        }
        fixed (byte* vertexNamePtr = vertexName)
        fixed (byte* fragmentNamePtr = fragmentName)
        {
            PipelineShaderStageCreateInfo[] stages =
            [
                new()
                {
                    SType = StructureType.PipelineShaderStageCreateInfo,
                    Stage = ShaderStageFlags.VertexBit,
                    Module = shader.Module,
                    PName = vertexNamePtr,
                },
                new()
                {
                    SType = StructureType.PipelineShaderStageCreateInfo,
                    Stage = ShaderStageFlags.FragmentBit,
                    Module = shader.Module,
                    PName = fragmentNamePtr,
                },
            ];
            VertexInputBindingDescription binding = new()
            {
                Binding = 0,
                Stride = (uint)(
                    desc.VertexLayout == VertexLayout.Position3Normal3UV2
                        ? VertexLayouts.Position3Normal3UV2StrideBytes
                        : VertexLayouts.Position2StrideBytes
                ),
                InputRate = VertexInputRate.Vertex,
            };
            VertexInputAttributeDescription[] attributes = desc.VertexLayout switch
            {
                VertexLayout.Position2 =>
                [
                    new()
                    {
                        Location = 0,
                        Binding = 0,
                        Format = Format.R32G32Sfloat,
                        Offset = 0,
                    },
                ],
                VertexLayout.Position3Normal3UV2 =>
                [
                    new()
                    {
                        Location = 0,
                        Binding = 0,
                        Format = Format.R32G32B32Sfloat,
                        Offset = 0,
                    },
                    new()
                    {
                        Location = 1,
                        Binding = 0,
                        Format = Format.R32G32B32Sfloat,
                        Offset = 12,
                    },
                    new()
                    {
                        Location = 2,
                        Binding = 0,
                        Format = Format.R32G32Sfloat,
                        Offset = 24,
                    },
                ],
                _ => [],
            };
            PipelineVertexInputStateCreateInfo vertexInput = new()
            {
                SType = StructureType.PipelineVertexInputStateCreateInfo,
                VertexBindingDescriptionCount = desc.VertexLayout == VertexLayout.None ? 0u : 1u,
                PVertexBindingDescriptions =
                    desc.VertexLayout == VertexLayout.None ? null : &binding,
                VertexAttributeDescriptionCount = (uint)attributes.Length,
                PVertexAttributeDescriptions = null,
            };
            PipelineInputAssemblyStateCreateInfo inputAssembly = new()
            {
                SType = StructureType.PipelineInputAssemblyStateCreateInfo,
                Topology =
                    desc.Topology == SilkEngine.Rendering.PrimitiveTopology.LineList
                        ? Silk.NET.Vulkan.PrimitiveTopology.LineList
                        : Silk.NET.Vulkan.PrimitiveTopology.TriangleList,
                PrimitiveRestartEnable = false,
            };
            PipelineViewportStateCreateInfo viewportState = new()
            {
                SType = StructureType.PipelineViewportStateCreateInfo,
                ViewportCount = 1,
                ScissorCount = 1,
            };
            PipelineRasterizationStateCreateInfo rasterization = new()
            {
                SType = StructureType.PipelineRasterizationStateCreateInfo,
                PolygonMode = PolygonMode.Fill,
                CullMode = desc.Cull switch
                {
                    CullMode.Back => CullModeFlags.BackBit,
                    CullMode.Front => CullModeFlags.FrontBit,
                    _ => CullModeFlags.None,
                },
                FrontFace = desc.Target.Id != 0 ? FrontFace.Clockwise : FrontFace.CounterClockwise,
                LineWidth = 1f,
            };
            PipelineMultisampleStateCreateInfo multisample = new()
            {
                SType = StructureType.PipelineMultisampleStateCreateInfo,
                RasterizationSamples = SampleCountFlags.Count1Bit,
            };
            PipelineDepthStencilStateCreateInfo depthStencil = new()
            {
                SType = StructureType.PipelineDepthStencilStateCreateInfo,
                DepthTestEnable = desc.DepthTest,
                DepthWriteEnable = desc.DepthWrite,
                DepthCompareOp = CompareOp.LessOrEqual,
                DepthBoundsTestEnable = false,
                StencilTestEnable = false,
                MinDepthBounds = 0,
                MaxDepthBounds = 1,
            };
            PipelineColorBlendAttachmentState blendAttachment = new()
            {
                BlendEnable = desc.Blend != BlendMode.None,
                SrcColorBlendFactor =
                    desc.Blend == BlendMode.Additive ? BlendFactor.One : BlendFactor.SrcAlpha,
                DstColorBlendFactor =
                    desc.Blend == BlendMode.Additive
                        ? BlendFactor.One
                        : BlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = BlendOp.Add,
                SrcAlphaBlendFactor = BlendFactor.One,
                DstAlphaBlendFactor =
                    desc.Blend == BlendMode.Additive ? BlendFactor.One : BlendFactor.Zero,
                AlphaBlendOp = BlendOp.Add,
                ColorWriteMask =
                    ColorComponentFlags.RBit
                    | ColorComponentFlags.GBit
                    | ColorComponentFlags.BBit
                    | ColorComponentFlags.ABit,
            };
            PipelineColorBlendStateCreateInfo colorBlend = new()
            {
                SType = StructureType.PipelineColorBlendStateCreateInfo,
                AttachmentCount = 1,
                PAttachments = &blendAttachment,
            };
            DynamicState[] dynamicStates = [DynamicState.Viewport, DynamicState.Scissor];
            PipelineDynamicStateCreateInfo dynamicState = new()
            {
                SType = StructureType.PipelineDynamicStateCreateInfo,
                DynamicStateCount = (uint)dynamicStates.Length,
            };
            fixed (DescriptorSetLayoutBinding* descriptorBindingPtr = descriptorBindings)
            {
                if (descriptorBindingCount > 0)
                {
                    DescriptorSetLayoutCreateInfo descriptorSetLayoutInfo = new()
                    {
                        SType = StructureType.DescriptorSetLayoutCreateInfo,
                        BindingCount = (uint)descriptorBindingCount,
                        PBindings = descriptorBindingPtr,
                    };
                    Check(
                        _vk.CreateDescriptorSetLayout(
                            _device,
                            &descriptorSetLayoutInfo,
                            null,
                            &descriptorSetLayout
                        ),
                        "descriptor set layout"
                    );
                }
                PipelineLayoutCreateInfo layoutInfo = new()
                {
                    SType = StructureType.PipelineLayoutCreateInfo,
                };
                DescriptorSetLayout setLayoutLocal = descriptorSetLayout;
                if (descriptorBindingCount > 0)
                {
                    layoutInfo.SetLayoutCount = 1;
                    layoutInfo.PSetLayouts = &setLayoutLocal;
                }
                Check(
                    _vk.CreatePipelineLayout(_device, &layoutInfo, null, out pipelineLayout),
                    "pipeline layout"
                );
                fixed (PipelineShaderStageCreateInfo* stagePtr = stages)
                fixed (VertexInputAttributeDescription* attributePtr = attributes)
                fixed (DynamicState* dynamicStatePtr = dynamicStates)
                {
                    vertexInput.PVertexAttributeDescriptions = attributePtr;
                    dynamicState.PDynamicStates = dynamicStatePtr;
                    GraphicsPipelineCreateInfo pipelineInfo = new()
                    {
                        SType = StructureType.GraphicsPipelineCreateInfo,
                        StageCount = (uint)stages.Length,
                        PStages = stagePtr,
                        PVertexInputState = &vertexInput,
                        PInputAssemblyState = &inputAssembly,
                        PViewportState = &viewportState,
                        PRasterizationState = &rasterization,
                        PMultisampleState = &multisample,
                        PDepthStencilState = &depthStencil,
                        PColorBlendState = &colorBlend,
                        PDynamicState = &dynamicState,
                        Layout = pipelineLayout,
                        RenderPass = targetRenderPass,
                        Subpass = 0,
                    };
                    Check(
                        _vk.CreateGraphicsPipelines(
                            _device,
                            default,
                            1,
                            &pipelineInfo,
                            null,
                            &pipeline
                        ),
                        "graphics pipeline"
                    );
                }
            }
        }
        PipelineStateHandle handle = new(++_nextResourceId);
        _pipelines.Add(
            handle.Id,
            new PipelineRecord(pipeline, pipelineLayout, descriptorSetLayout, uniformBindings)
        );
        return handle;
    }

    public void SetPipelineState(PipelineStateHandle pipelineState)
    {
        if (!_pipelines.TryGetValue(pipelineState.Id, out PipelineRecord pipeline))
            throw new ArgumentException(
                $"Unknown pipeline handle {pipelineState.Id}.",
                nameof(pipelineState)
            );
        _boundPipeline = pipeline;
    }

    private DescriptorSet CreateDescriptorSet(
        in PipelineRecord pipeline,
        IReadOnlyDictionary<
            uint,
            (Silk.NET.Vulkan.Buffer Buffer, ulong Offset, ulong Range)
        > uniforms,
        TextureRecord? texture
    )
    {
        DescriptorSetLayout layout = pipeline.DescriptorSetLayout;
        DescriptorSetAllocateInfo allocateInfo = new()
        {
            SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = _descriptorPool,
            DescriptorSetCount = 1,
            PSetLayouts = &layout,
        };
        Check(
            _vk.AllocateDescriptorSets(_device, in allocateInfo, out DescriptorSet set),
            "allocate descriptor set"
        );
        foreach (UniformBinding uniform in pipeline.Uniforms)
        {
            if (!uniforms.TryGetValue(uniform.Binding, out var bound))
                throw new RenderDeviceException(
                    $"No uniform buffer is bound for descriptor binding {uniform.Binding}."
                );
            DescriptorBufferInfo bufferInfo = new()
            {
                Buffer = bound.Buffer,
                Offset = bound.Offset,
                Range = uniform.Size,
            };
            DescriptorSet setLocal = set;
            WriteDescriptorSet write = new()
            {
                SType = StructureType.WriteDescriptorSet,
                DstSet = setLocal,
                DstBinding = uniform.Binding,
                DescriptorCount = 1,
                DescriptorType = DescriptorType.UniformBuffer,
                PBufferInfo = &bufferInfo,
            };
            _vk.UpdateDescriptorSets(_device, 1, &write, 0, null);
        }
        bool hasSamplerBinding = true;
        foreach (UniformBinding uniform in pipeline.Uniforms)
            if (uniform.Binding == 1)
                hasSamplerBinding = false;
        if (hasSamplerBinding)
        {
            if (texture is not TextureRecord boundTexture)
                throw new RenderDeviceException("No texture is bound for descriptor binding 1.");
            DescriptorImageInfo imageInfo = new()
            {
                Sampler = boundTexture.Sampler,
                ImageView = boundTexture.View,
                ImageLayout = ImageLayout.ShaderReadOnlyOptimal,
            };
            DescriptorSet setLocal = set;
            WriteDescriptorSet write = new()
            {
                SType = StructureType.WriteDescriptorSet,
                DstSet = setLocal,
                DstBinding = 1,
                DescriptorCount = 1,
                DescriptorType = DescriptorType.CombinedImageSampler,
                PImageInfo = &imageInfo,
            };
            _vk.UpdateDescriptorSets(_device, 1, &write, 0, null);
        }
        return set;
    }

    public void DestroyTexture(TextureHandle texture)
    {
        if (!_textures.Remove(texture.Id, out TextureRecord record))
            return;
        if (!record.Owned)
            return;
        _vk.DestroySampler(_device, record.Sampler, null);
        _vk.DestroyImageView(_device, record.View, null);
        _vk.DestroyImage(_device, record.Image, null);
        _vk.FreeMemory(_device, record.Memory, null);
    }

    public void DestroyShader(ShaderHandle shader)
    {
        if (_shaders.Remove(shader.Id, out ShaderRecord record))
            _vk.DestroyShaderModule(_device, record.Module, null);
    }

    public void DestroyPipelineState(PipelineStateHandle pipelineState)
    {
        if (_pipelines.Remove(pipelineState.Id, out PipelineRecord record))
        {
            _vk.DestroyPipeline(_device, record.Pipeline, null);
            _vk.DestroyPipelineLayout(_device, record.Layout, null);
            if (record.DescriptorSetLayout.Handle != 0)
                _vk.DestroyDescriptorSetLayout(_device, record.DescriptorSetLayout, null);
        }
    }

    public void DrawIndexed(int indexCount, int startIndex, int baseVertex)
    {
        if (indexCount < 0 || startIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(indexCount));
        _pendingIndexCount = indexCount;
        _pendingIndexStart = startIndex;
        _pendingBaseVertex = baseVertex;
        _frameOps.Add(
            new DrawOp(
                _boundPipeline,
                _boundVertexBuffer,
                _hasBoundVertexBuffer,
                _boundIndexBuffer,
                _hasBoundIndexBuffer,
                _boundIndexType,
                true,
                indexCount,
                startIndex,
                baseVertex,
                0,
                new Dictionary<uint, (Silk.NET.Vulkan.Buffer, ulong, ulong)>(_boundUniforms),
                _boundTexture,
                _viewportX,
                _viewportY,
                _viewportWidth,
                _viewportHeight,
                _scissorX,
                _scissorY,
                _scissorWidth,
                _scissorHeight,
                _hasScissor
            )
        );
    }

    public void Draw(int vertexCount, int startVertex)
    {
        if (vertexCount < 0 || startVertex < 0)
            throw new ArgumentOutOfRangeException(nameof(vertexCount));
        _pendingVertexCount = vertexCount;
        _pendingStartVertex = startVertex;
        _frameOps.Add(
            new DrawOp(
                _boundPipeline,
                _boundVertexBuffer,
                _hasBoundVertexBuffer,
                _boundIndexBuffer,
                _hasBoundIndexBuffer,
                _boundIndexType,
                false,
                vertexCount,
                0,
                0,
                startVertex,
                new Dictionary<uint, (Silk.NET.Vulkan.Buffer, ulong, ulong)>(_boundUniforms),
                _boundTexture,
                _viewportX,
                _viewportY,
                _viewportWidth,
                _viewportHeight,
                _scissorX,
                _scissorY,
                _scissorWidth,
                _scissorHeight,
                _hasScissor
            )
        );
    }

    public void Barrier() { }

    private static NotSupportedException Unsupported() =>
        new("Vulkan clear backend only implements window clear/present.");

    private static void Check(Result result, string what)
    {
        if (result != Result.Success)
            throw new RenderDeviceException($"Vulkan {what} failed: {result}.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _vk.QueueWaitIdle(_queue);
        foreach (BufferRecord record in _buffers.Values)
        {
            _vk.DestroyBuffer(_device, record.Buffer, null);
            _vk.FreeMemory(_device, record.Memory, null);
        }
        _buffers.Clear();
        foreach (TextureRecord record in _textures.Values)
        {
            if (!record.Owned)
                continue;
            _vk.DestroySampler(_device, record.Sampler, null);
            _vk.DestroyImageView(_device, record.View, null);
            _vk.DestroyImage(_device, record.Image, null);
            _vk.FreeMemory(_device, record.Memory, null);
        }
        _textures.Clear();
        foreach (uint id in _renderTargets.Keys.ToArray())
            DestroyRenderTarget(new RenderTargetHandle(id));
        DestroyWindowAttachments();
        foreach (PipelineRecord record in _pipelines.Values)
        {
            _vk.DestroyPipeline(_device, record.Pipeline, null);
            _vk.DestroyPipelineLayout(_device, record.Layout, null);
            if (record.DescriptorSetLayout.Handle != 0)
                _vk.DestroyDescriptorSetLayout(_device, record.DescriptorSetLayout, null);
        }
        _pipelines.Clear();
        foreach (ShaderRecord shader in _shaders.Values)
            _vk.DestroyShaderModule(_device, shader.Module, null);
        _shaders.Clear();
        if (_descriptorPool.Handle != 0)
            _vk.DestroyDescriptorPool(_device, _descriptorPool, null);
        _vk.DestroyCommandPool(_device, _commandPool, null);
        _swapchainApi.DestroySwapchain(_device, _swapchain, null);
        _vk.DestroyDevice(_device, null);
        _surfaceApi.DestroySurface(_instance, _surface, null);
        _vk.DestroyInstance(_instance, null);
        _vk.Dispose();
        _window.Dispose();
    }
}
