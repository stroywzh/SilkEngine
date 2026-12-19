namespace SilkEngine.Rendering;

/// <summary>Logical kind of a graph resource.</summary>
public enum GraphResourceKind : byte
{
    /// <summary>Color render-target texture.</summary>
    ColorTexture,

    /// <summary>Depth render-target texture.</summary>
    DepthTexture,

    /// <summary>Combined RGBA8 color and depth render target.</summary>
    RenderTarget,
}

/// <summary>Pixel format of a logical graph resource.</summary>
public enum GraphPixelFormat : byte
{
    /// <summary>8-bit RGBA color.</summary>
    Rgba8,

    /// <summary>32-bit depth.</summary>
    Depth32,
}

/// <summary>How a pass accesses a graph resource.</summary>
public enum GraphAccess : byte
{
    /// <summary>Reads the resource.</summary>
    Read,

    /// <summary>Writes the resource, initializing it according to the load action.</summary>
    Write,

    /// <summary>Reads and writes the resource within one pass.</summary>
    ReadWrite,
}

/// <summary>How a write initializes a graph resource.</summary>
public enum GraphLoadAction : byte
{
    /// <summary>Keeps previous contents; the resource must already be initialized.</summary>
    Load,

    /// <summary>Clears the resource before use.</summary>
    Clear,

    /// <summary>Discards previous contents before writing.</summary>
    DontCare,
}

/// <summary>Describes a logical graph resource: kind, pixel size, format and sample count.</summary>
/// <remarks>For a transient <see cref="GraphResourceKind.RenderTarget"/>, a zero width and height means
/// "use the current drawable size".</remarks>
public readonly record struct GraphResourceDescription(
    GraphResourceKind Kind,
    int Width,
    int Height,
    GraphPixelFormat Format,
    int SampleCount = 1);

/// <summary>Logical handle issued for one graph resource within one frame; never a device handle.</summary>
public readonly record struct GraphResourceHandle(int GraphId, ulong FrameIndex, int Index);

internal sealed record GraphResourceEntry(
    GraphResourceKey Key,
    int Index,
    GraphResourceDescription Description,
    RenderHandle? ImportedHandle);

internal readonly record struct GraphResourceUse(
    RenderPassId PassId,
    int OrderIndex,
    GraphResourceKey Key,
    GraphAccess Access,
    GraphResourceDescription? ExpectedDescription,
    GraphLoadAction? LoadAction);
