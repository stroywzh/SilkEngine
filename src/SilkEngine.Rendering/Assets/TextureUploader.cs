using SilkEngine;
using SilkEngine.Asset.Payload;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Project uploader for decoded RGBA texture assets.</summary>
internal sealed class TextureUploader : IAssetUploader
{
    public Type AssetType => typeof(Texture);

    public AssetUploadResult TryUpload(
        in AssetUploadContext context,
        out IRuntimeBinding binding
    )
    {
        binding = null!;
        if (!context.TryGetAsset<Texture>(out Texture texture))
            return AssetUploadResult.Failed;
        if (!context.TryPeekPayload<TexturePayload>(out TexturePayload payload))
            return AssetUploadResult.Failed;

        TextureHandle handle;
        try
        {
            handle = context.Device.CreateTexture(
                new TextureDesc(
                    texture.Width,
                    texture.Height,
                    texture.Format,
                    texture.ColorSpace,
                    texture.MipCount,
                    payload.Rgba32
                )
            );
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        {
            Log.Exception(error);
            return AssetUploadResult.Failed;
        }

        binding = new TextureBinding { Texture = texture, Handle = handle };
        return AssetUploadResult.Uploaded;
    }
}
