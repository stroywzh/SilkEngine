using SilkEngine;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Project render resource for one uploaded texture.</summary>
internal sealed class TextureBinding : ITextureResource
{
    public required Texture Texture { get; init; }

    public required TextureHandle Handle { get; init; }

    public int Width => Texture.Width;

    public int Height => Texture.Height;

    public void Destroy(IRenderDevice device) => device.DestroyTexture(Handle);
}
