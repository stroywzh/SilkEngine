using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering.BuiltIn;

internal static class BuiltInRenderAssets
{
    internal static RenderAssetBindingTable CreateBindingTable() =>
        new(
            new IAssetUploader[] { new TextureUploader(), new MeshUploader(), new ShaderUploader() }
        );
}
