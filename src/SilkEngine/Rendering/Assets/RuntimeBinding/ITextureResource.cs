namespace SilkEngine.Rendering.Assets;

/// <summary>Render resource behind a sampled texture: the device handle plus source size.</summary>
public interface ITextureResource : IRuntimeBinding
{
    /// <summary>Device texture handle owned by this resource.</summary>
    TextureHandle Handle { get; }

    /// <summary>Source width in pixels.</summary>
    int Width { get; }

    /// <summary>Source height in pixels.</summary>
    int Height { get; }
}
