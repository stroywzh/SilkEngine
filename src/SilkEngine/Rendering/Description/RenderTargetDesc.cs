using SilkEngine.Asset;

namespace SilkEngine.Rendering;

/// <summary>Creation parameters of an offscreen render target.</summary>
public readonly record struct RenderTargetDesc(
    int Width,
    int Height,
    TextureFormat ColorFormat,
    TextureColorSpace ColorSpace,
    bool HasDepth = true,
    int SampleCount = 1
);
