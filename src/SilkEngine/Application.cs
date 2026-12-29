using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Rendering;

namespace SilkEngine;

/// <summary>Host-facing application registrations and engine-wide switches.</summary>
public class Application
{
    public static Vector2Int WindowInitialSize = new Vector2Int(800, 600);

    /// <summary>Rendering backend used by the main loop.</summary>
    public static IRenderBackend RenderBackend = null!;

    /// <summary>Rendering pipeline used by the main loop.</summary>
    public static IRenderPipeline RenderPipeline = null!;

    /// <summary>Whether the host embeds the engine instead of owning the process.</summary>
    public static bool IsEmbed = false;

    /// <summary>Whether the engine main loop is running.</summary>
    public static bool IsRunning { get; internal set; }

    /// <summary>Synchronization context of the main loop thread; <c>null</c> before the loop starts and after it stops.</summary>
    public static SynchronizationContext? MainThreadContext { get; internal set; }

    /// <summary>Managed id of the main loop thread; 0 while the loop is not running.</summary>
    public static int MainThreadId { get; internal set; }

    /// <summary>Whether the calling thread is the running main loop thread.</summary>
    public static bool IsMainThread =>
        MainThreadId != 0 && Environment.CurrentManagedThreadId == MainThreadId;

    /// <summary>Registry of asset type ids to serializers; frozen after first use.</summary>
    /// <remarks>Registered by the main loop before startup; not part of the application surface.</remarks>
    internal static Dictionary<AssetTypeId, IAssetSerializer> AssetSerializers { get; set; } =
        new Dictionary<AssetTypeId, IAssetSerializer> { };

    /// <summary>Typed frame-input layout frozen for the current engine run.</summary>
    internal static FrameInputLayout FrameInputLayout = null!;

    /// <summary>Asset worker tuning; read when the worker starts or when a request is submitted.</summary>
    public static class AssetSetting
    {
        /// <summary>Grace window between a refcount reaching zero and the asset being unregistered.</summary>
        public static TimeSpan DeferredReleaseWindow = TimeSpan.FromMilliseconds(1000);

        /// <summary>Maximum number of pending load requests (queued plus in-flight decodes); submitting beyond it throws; values ≤ 0 disable the limit.</summary>
        public static int MaxPendingRequests = 1024;

        /// <summary>Number of decoding tasks allowed to run on the thread pool at the same time.</summary>
        public static int DecodeConcurrency = Math.Clamp(Environment.ProcessorCount - 1, 1, 4);

        /// <summary>Maximum number of completed requests the main loop pumps per frame.</summary>
        public static int CompletionPumpBudget = DefaultCompletionPumpBudget;
        public const int DefaultCompletionPumpBudget = 256;

        /// <summary>Upper bound the asset worker waits for in-flight decodes while shutting down.</summary>
        public static TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

        /// <summary>Maximum asset upload attempts the render side performs per frame; values ≤ 0 disable the limit.</summary>
        public static int MaxUploadsPerFrame = 4;

        /// <summary>Maximum asset bytes the render side uploads per frame; 0 disables the limit.</summary>
        public static long MaxUploadBytesPerFrame = 16 * 1024 * 1024;

        /// <summary>Asset library root written by the host before the main loop starts; the runtime loads its table and artifacts from it.</summary>
        public static string? LibraryPath = null;
    }

    /// <summary>Module-level log switches.</summary>
    public static class LogSetting
    {
        /// <summary>Master switch; when false, nothing is written.</summary>
        public static bool EnableLog = true;

        /// <summary>Whether the main loop writes its frame/stop messages.</summary>
        public static bool EnableMainThreadLog = true;

        /// <summary>Whether the render side writes per-frame upload/resize messages.</summary>
        public static bool EnableRenderLog = true;
    }
}
