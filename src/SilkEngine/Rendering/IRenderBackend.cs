namespace SilkEngine.Rendering;

/// <summary>Owns the device, its optional presentation surface and the command-buffer queue.</summary>
public interface IRenderBackend : IDisposable
{
    /// <summary>Gets the backend display name.</summary>
    string Name { get; }

    /// <summary>Gets the device created by <see cref="Initialize"/>, or <c>null</c> before initialization and after disposal.</summary>
    IRenderDevice? Device { get; }

    /// <summary>Gets the presentation surface, or <c>null</c> when rendering has no window.</summary>
    IRenderSurface? Surface { get; }

    /// <summary>Initializes the backend and creates its device.</summary>
    void Initialize();

    /// <summary>Rents a writable command buffer.</summary>
    ICommandBuffer RentCommandBuffer();

    /// <summary>Returns a command buffer without submitting it.</summary>
    void RecycleCommandBuffer(ICommandBuffer buffer);

    /// <summary>Submits a recording command buffer.</summary>
    void Submit(ICommandBuffer buffer);

    /// <summary>Executes one frame on the device.</summary>
    void ExecuteFrame(in FrameContext context);
}
