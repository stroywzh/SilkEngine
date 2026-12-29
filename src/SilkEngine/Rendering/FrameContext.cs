

namespace SilkEngine.Rendering;

/// <summary>Read-only snapshot of one frame, handed to the pipeline for recording.</summary>
public readonly struct FrameContext
{
    /// <summary>Pipeline that records this frame; <c>null</c> in <c>default</c>.</summary>
    public IRenderPipeline? Pipeline { get; }

    /// <summary>1-based index of the frame being recorded; zero for <c>default</c>.</summary>
    public ulong FrameIndex { get; }

    /// <summary>Typed inputs captured on the main thread for this frame; valid until the frame finishes.</summary>
    public FrameInputs Inputs { get; }

    /// <summary>Creates a frame snapshot; the render thread is the only caller.</summary>
    internal FrameContext(
        IRenderPipeline? pipeline,
        ulong frameIndex,
        FrameInputs? inputs
    )
    {
        Pipeline = pipeline;
        FrameIndex = frameIndex;
        Inputs = inputs ?? FrameInputs.Empty;
    }
}

/// <summary>Execution context handed to every command executor.</summary>
public ref struct CommandContext
{
    /// <summary>Device that executes the recorded commands.</summary>
    public IRenderDevice Device { get; internal set; }

    internal CommandContext(IRenderDevice device) => Device = device;
}
