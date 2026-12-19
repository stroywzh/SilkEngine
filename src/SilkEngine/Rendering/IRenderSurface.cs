namespace SilkEngine.Rendering;

/// <summary>A presentation surface driven by the host on the render thread.</summary>
/// <remarks>The backend owns the surface lifetime. It reports window state and drawable size, pumps events,
/// and presents a completed frame; it does not own device resources.</remarks>
public interface IRenderSurface
{
    /// <summary>Gets whether new rendering must stop because the surface is closing.</summary>
    bool IsClosing { get; }

    /// <summary>Gets the drawable size in pixels; a zero dimension means "not known yet".</summary>
    /// <remarks>Read on the render thread after <see cref="PumpEvents"/>, so a pending resize is
    /// already reflected when the value is observed.</remarks>
    (int Width, int Height) FramebufferSize { get; }

    /// <summary>Pumps window events without executing a submit.</summary>
    /// <remarks>Exceptions propagate to the render loop and fault its cross-thread protocol.</remarks>
    void PumpEvents();

    /// <summary>Presents the frame just executed.</summary>
    void Present();
}
